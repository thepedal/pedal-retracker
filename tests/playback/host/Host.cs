// Plays a .bmxml on the real Pedal Tracker source, following ReBuzz's WorkManager chunk by chunk.
// usage: host song.bmxml out_dir rate [passes] ; writes one stereo float file per machine (after its connection) and tempo.txt
using System; using System.Collections.Generic; using System.Collections.ObjectModel; using System.ComponentModel; using System.IO; using System.Linq; using System.Reflection; using System.Text; using System.Xml; using System.Xml.Linq;
using Buzz.MachineInterface; using BuzzGUI.Interfaces; using WDE.PedalTracker;
class Px : DispatchProxy {
  public Dictionary<string, Func<object[], object>> H = new();
  protected override object Invoke(MethodInfo m, object[] a) { if (H.TryGetValue(m.Name, out var f)) return f(a); if (m.Name.StartsWith("add_")||m.Name.StartsWith("remove_")||m.ReturnType==typeof(void)) return null; return m.ReturnType.IsValueType ? Activator.CreateInstance(m.ReturnType) : null; }
  public static T Make<T>(params (string, Func<object[], object>)[] h) where T : class { var o = Create<T, Px>(); foreach (var (k, f) in h) ((Px)(object)o).H[k] = f; return o; }
}
class BuzzHost : IBuzzMachineHost { public IMachine Machine {get;set;} public MasterInfo MasterInfo {get;} = new(); public SubTickInfo SubTickInfo {get;} = new(); public int MsToSamples(float t)=>(int)(t*MasterInfo.SamplesPerSec/1000); public int OutputChannelCount{get;set;} = 1; public int InputChannelCount{get;set;} }
class Mach { public string Name; public PedalTrackerMachine T; public BuzzHost H = new(); public int Tracks, Globals; public List<MemberInfo> GP=new(), TP=new(); public Dictionary<string,(int len, List<(int row,int col,int track,int val)>[] rows)> Pats; public Dictionary<int,(int span,string pat)> Seq=new(); public float L,R; public BinaryWriter Out; public BinaryWriter[] TO; public Sample[][] TB; public Voice[] V; public Sample[] Buf=new Sample[256]; }
class P0 {
  static string Dec(string s)=>XmlConvert.DecodeName(s);
  static Dictionary<string,(int,List<(int,int,int,int)>[])> Blob(byte[] b, string machine, Dictionary<string,int> lens, int expectCols) {
    int o=6; int I(){o+=4;return BitConverter.ToInt32(b,o-4);} string S(){int s=o;while(b[o]!=0)o++;return Encoding.Latin1.GetString(b,s,o++-s);}
    if (b[0]!=0xFF||b[1]!=1||BitConverter.ToInt32(b,2)!=b.Length) throw new Exception("blob header");
    var d=new Dictionary<string,(int,List<(int,int,int,int)>[])>(); int n=I();
    for(int p=0;p<n;p++){ var nm=S(); int beats=I(); if(I()!=4) throw new Exception("rpb"); int cols=I(); if(cols!=expectCols) throw new Exception($"cols {cols} != {expectCols}"); int len=lens[nm]; if(beats!=(len+3)/4) throw new Exception("beats");
      var rows=new List<(int,int,int,int)>[len];
      for(int c=0;c<cols;c++){ if(S()!=machine) throw new Exception("name"); int col=I(),tr=I(); o++; int ec=I(); for(int e=0;e<ec;e++){int pos=I(),v=I(); (rows[pos/240]??=new()).Add((pos/240,col,tr,v));} for(int q=0;q<beats;q++) if(I()!=4) throw new Exception("tail"); }
      d[nm]=(len,rows); }
    if(o!=b.Length) throw new Exception("blob end"); return d; }
  static void Main(string[] a) {
    var raw=File.ReadAllBytes(a[0]); if(raw[0]!=0xEF) throw new Exception("no BOM");
    var x=XDocument.Load(new MemoryStream(raw)).Root; Directory.CreateDirectory(a[1]); int sr=int.Parse(a[2]);
    int V(XElement e,string n)=>int.Parse(e.Element(n).Value);
    // waves; ReBuzz drops the last point (SetDataAsFloat)
    var waves=new IWave[200];
    foreach(var w in x.Element("Waves").Elements()){ var l=w.Element("Layers").Element("Layer"); var by=Convert.FromBase64String(l.Element("Samples").Value); int n=V(l,"SampleCount"); if(by.Length!=n*4) throw new Exception("samples"); var f=new float[n]; Buffer.BlockCopy(by,0,f,0,by.Length); for(int i=0;i<n;i++) f[i]/=32768f; if(Environment.GetEnvironmentVariable("LASTFIX")!="1") f[n-1]=0;
      int ls=V(l,"LoopStart"),le=V(l,"LoopEnd"),rt=V(l,"RootNote"),rate=V(l,"SampleRate"); if(le>n) throw new Exception("loop");
      var lay=Px.Make<IWaveLayer>(("get_SampleCount",_=>n),("get_RootNote",_=>rt),("get_SampleRate",_=>rate),("get_LoopStart",_=>ls),("get_LoopEnd",_=>le),("get_ChannelCount",_=>1),("GetDataAsFloat",q=>{var dst=(float[])q[0];int oo=(int)q[1],st=(int)q[2],of=(int)q[4],ct=(int)q[5];for(int i=0;i<ct;i++)dst[oo+i*st]=f[of+i];return null;}));
      var fl=w.Element("Flags").Value==""?0:Enum.Parse<WaveFlags>(w.Element("Flags").Value.Replace(' ',',')); float vol=float.Parse(w.Element("Volume").Value,System.Globalization.CultureInfo.InvariantCulture); var ro=new ReadOnlyCollection<IWaveLayer>(new[]{lay}); string wn=w.Element("Name").Value;
      waves[V(w,"Index")]=Px.Make<IWave>(("get_Layers",_=>ro),("get_Flags",_=>fl),("get_Volume",_=>vol),("get_Name",_=>wn)); }
    int pos=0; bool playing=true; var rw=new ReadOnlyCollection<IWave>(waves); var wt=Px.Make<IWavetable>(("get_Waves",_=>rw)); var song=Px.Make<ISong>(("get_Wavetable",_=>wt),("get_PlayPosition",_=>pos)); var buzz=Px.Make<IBuzz>(("get_Song",_=>song),("get_Playing",_=>playing),("get_OverrideAudioDriver",_=>Environment.GetEnvironmentVariable("OFFLINE")=="1"));
    var graph=Px.Make<IMachineGraph>(("get_Buzz",_=>buzz));
    var ms=x.Element("Machines").Elements().ToList(); var ed=ms.Where(m=>m.Element("Library").Value=="Modern Pattern Editor").ToDictionary(m=>m.Element("Name").Value);
    var con=x.Element("MachineConnections").Elements().Where(c=>c.Element("Destination").Value=="Master").ToDictionary(c=>c.Element("Source").Value); foreach(var e in ed.Keys) if(!con.ContainsKey(e)) throw new Exception("editor not connected");
    var seqs=x.Element("Sequences").Elements().ToDictionary(s=>Dec(s.Element("Machine").Value)); var L=new List<Mach>(); Mach master=null; int bpm=0,tpb=0;
    foreach(var m in ms){ string lib=m.Element("Library").Value; if(lib=="Modern Pattern Editor"||m.Element("Type").Value=="Effect") continue; var q=new Mach{Name=Dec(m.Element("Name").Value)}; var pg=m.Element("ParameterGroups").Elements().ToList();
      var gl=pg[1].Element("Parameters").Elements().ToList(); q.Globals=gl.Count; var tl=pg[2].Element("Parameters").Elements().ToList(); q.Tracks=V(pg[2],"TrackCount"); var lens=m.Element("Patterns").Elements().ToDictionary(p=>p.Element("Name").Value,p=>V(p,"Length"));
      int GV(XElement p)=>V(p.Element("Values").Elements().First(),"Value");
      q.Pats=Blob(Convert.FromBase64String(ed[m.Element("EditorMachine").Value].Element("Data").Value),q.Name,lens,q.Globals+q.Tracks*tl.Count);
      int end=0; foreach(var e in seqs[q.Name].Element("Events").Elements()){ int t=V(e,"Time"),sp=V(e,"Span"); string pn=e.Element("Pattern").Value; if(lens[pn]!=sp||t<end) throw new Exception("sequence"); end=t+sp; q.Seq[t]=(sp,pn);} 
      if(lib=="Master"){master=q; bpm=GV(gl[1]); tpb=GV(gl[2]); continue;}
      var members=typeof(PedalTrackerMachine).GetMembers().Where(z=>z.GetCustomAttribute<ParameterDecl>()!=null).OrderBy(z=>z.MetadataToken).ToList(); q.GP=typeof(PedalTrackerMachine).GetProperties().Where(z=>z.GetCustomAttribute<ParameterDecl>()!=null).Cast<MemberInfo>().ToList(); q.TP=typeof(PedalTrackerMachine).GetMethods().Where(z=>z.GetCustomAttribute<ParameterDecl>()!=null).Cast<MemberInfo>().ToList();
      string PN(MemberInfo z)=>z.GetCustomAttribute<ParameterDecl>().Name; List<MemberInfo> Match(List<MemberInfo> own,List<XElement> saved)=>saved.Select(z=>own.Single(y=>PN(y)==Dec(z.Element("Name").Value))).ToList(); q.GP=Match(q.GP,gl); q.TP=Match(q.TP,tl);
      int nt=q.Tracks; q.H.Machine=Px.Make<IMachine>(("get_Graph",_=>graph),("get_TrackCount",_=>nt),("get_Name",_=>q.Name)); q.H.MasterInfo.SamplesPerSec=sr; q.T=new PedalTrackerMachine(q.H);
      var own=Convert.FromBase64String(m.Element("Data").Value); if(own.Length>5&&own[0]==2&&BitConverter.ToInt32(own,1) is var on&&on>0){ if(on!=own.Length-5) throw new Exception("machine data length"); q.T.MachineState=(TrackerState)new System.Xml.Serialization.XmlSerializer(typeof(TrackerState)).Deserialize(new MemoryStream(own,5,on)); }
      for(int i=0;i<gl.Count;i++) Set(q,i,0,GV(gl[i]));
      for(int i=0;i<tl.Count;i++) if(Dec(tl[i].Element("Name").Value)=="Pan") foreach(var z in tl[i].Element("Values").Elements()) if(V(z,"Value")!=128) Set(q,q.Globals+i,V(z,"Track"),V(z,"Value"));
      var c=con[m.Element("Name").Value]; double p=V(c,"Pan")/16384.0*Math.PI/4; float amp=V(c,"Amp")/16384f; q.L=(float)(Math.Sqrt(2)*Math.Cos(p))*amp; q.R=(float)(Math.Sqrt(2)*Math.Sin(p))*amp; if(Environment.GetEnvironmentVariable("EPP")=="1"){ int pn=V(c,"Pan"); if(pn<=16384) q.L=amp; if(pn>=16384) q.R=amp; } q.Out=new BinaryWriter(File.Create(Path.Combine(a[1],q.Name+".f32"))); L.Add(q); }
    int len=V(x,"SongEnd"), ls0=V(x,"LoopStart"); int passes=a.Length>3?int.Parse(a[3]):1; double asp=60.0*sr/(bpm*(double)tpb); int nb=bpm,ntp=tpb, spt=0, pit=0; var log=new StreamWriter(Path.Combine(a[1],"rows.txt")); long total=0; float peak=0;
    foreach(var q in L.Prepend(master)) foreach(var z in new[]{0}){}
    int rowNo=0; int E(string k,int d)=>int.TryParse(Environment.GetEnvironmentVariable(k),out var v)?v:d;
    bool TR=E("TRACKS",0)==1; var TD=E("TICKDUMP",0)==1?new StreamWriter(Path.Combine(a[1],"ticks.txt")):null; var PD=E("PANDUMP",0)==1?new StreamWriter(Path.Combine(a[1],"pan.txt")):null; int B=E("BUF",0),F=E("PHASE",0),SR=E("SUBRES",1); bool SUB=E("SUB",0)==1; int ib=E("BPM0",0); if(ib>0){bpm=nb=ib;asp=60.0*sr/(bpm*(double)tpb);} int spit=0,stp=0,srem=0,sn=Math.Max(1,(int)asp/260/SR); double sasp=(int)asp/(double)sn; len=Math.Min(len,E("LEN",len)); var play=new Dictionary<Mach,(int start,int span,string pat)>();
    for(int ps=0;ps<passes;ps++) for(pos=ps==0?int.Parse(Environment.GetEnvironmentVariable("START")??"0"):ls0;pos<len;pos++,rowNo++){
      log.WriteLine(total); pit=0; bool first=true;
      while(true){
        if(pit==0&&first) spt=(int)asp;
        if(nb!=bpm||ntp!=tpb){ double o0=asp; bpm=nb;tpb=ntp; asp=60.0*sr/(bpm*(double)tpb); spt=(int)asp; pit=(int)(pit*asp/o0); sn=Math.Max(1,spt/260/SR); sasp=spt/(double)sn; spit=0; srem=0; stp=0; }
        int n=Math.Min(256,spt-pit); if(B>0) n=Math.Min(n,B-(int)((total+F)%B)); if(SUB){ if(spit==0||stp<=0){ stp=(int)sasp; srem+=spt%sn; if(srem>=sn){srem-=sn;stp++;} } n=Math.Min(n,stp-spit); } if(n<=0) break;
        if(first) foreach(var q in L.Prepend(master)){ if(!play.TryGetValue(q,out var pl)||pos<pl.start||pos>=pl.start+pl.span){ var hit=q.Seq.Where(s=>s.Key<=pos&&pos<s.Key+s.Value.span).ToList(); if(hit.Count==0){play.Remove(q);continue;} pl=(hit[0].Key,hit[0].Value.span,hit[0].Value.pat); play[q]=pl; }
          if(pos-pl.start>=q.Pats[pl.pat].len) throw new Exception($"{q.Name} {pl.pat} {pos}"); var ev=q.Pats[pl.pat].rows[pos-pl.start]; if(ev!=null) foreach(var e in ev){ if(q==master){ if(e.col==1) nb=e.val; else if(e.col==2) ntp=e.val; } else { if(Environment.GetEnvironmentVariable("SHOW")=="1") Console.WriteLine($"{q.Name} row {pos} {(e.col<q.Globals?q.GP[e.col].Name:q.TP[e.col-q.Globals].Name)} t{e.track} = {e.val:X2}"); Set(q,e.col,e.track,e.val); } } }
        foreach(var q in L){ var mi=q.H.MasterInfo; mi.SamplesPerTick=spt; mi.PosInTick=pit; mi.BeatsPerMin=bpm; mi.TicksPerBeat=tpb; Array.Clear(q.Buf); var outs=new List<Sample[]>{q.Buf}; if(TR){ q.TB??=Enumerable.Range(0,16).Select(_=>new Sample[256]).ToArray(); q.TO??=Enumerable.Range(0,q.Tracks).Select(z=>new BinaryWriter(File.Create(Path.Combine(a[1],$"{q.Name}_t{z+1:00}.trk")))).ToArray(); foreach(var z in q.TB){Array.Clear(z);outs.Add(z);} } q.T.Work(outs,n,(WorkModes)3); if(TD!=null){ q.V??=(Voice[])typeof(PedalTrackerMachine).GetField("_voices",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(q.T); int tk=(int)typeof(PedalTrackerMachine).GetField("_tick",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(q.T); for(int z=0;z<q.Tracks;z++){ var w=q.V[z]; double pr=w.Increment>0&&w.Snap!=null?3546895.0/(w.Increment*sr):0; TD.WriteLine(FormattableString.Invariant($"{rowNo} {tk} {z} {(w.Active&&w.TargetGain>0?1:0)} {w.ActiveWaveSlot} {(w.Trk.SynOn?w.Trk.SynShape:0)} {pr:0.00} {w.Volume*64:0.00} {q.Name}")); } } if(PD!=null){ q.V??=(Voice[])typeof(PedalTrackerMachine).GetField("_voices",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(q.T); int tk=(int)typeof(PedalTrackerMachine).GetField("_tick",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(q.T); for(int z=0;z<q.Tracks;z++) PD.WriteLine($"{q.Name} {z} {rowNo} {tk} {q.V[z].Trk.OutPan}"); } for(int i=0;i<n;i++){ float l=q.Buf[i].L/32768f*q.L,r=q.Buf[i].R/32768f*q.R; q.Out.Write(l);q.Out.Write(r);} if(TR) for(int z=0;z<q.Tracks;z++) for(int i=0;i<n;i++){ q.TO[z].Write(q.TB[z][i].L/32768f); q.TO[z].Write(q.TB[z][i].R/32768f); } }
        total+=n; pit+=n; spit+=n; if(SUB&&spit>=stp) spit=0; if(pit>=spt) { } first=false; if(pit>=spt) break; } }
    log.WriteLine(total); log.Close(); PD?.Close(); TD?.Close(); foreach(var q in L){ q.Out.Close(); if(q.TO!=null) foreach(var z in q.TO) z.Close(); } Environment.Exit(0);
  }
  static void Set(Mach q,int col,int tr,int v){ if(col<q.Globals){ var p=(PropertyInfo)q.GP[col]; p.SetValue(q.T,p.PropertyType==typeof(bool)?v!=0:v); } else { var m=(MethodInfo)q.TP[col-q.Globals]; m.Invoke(q.T,new object[]{m.GetParameters()[0].ParameterType==typeof(Note)?new Note(v):(object)v,tr}); } }
}
