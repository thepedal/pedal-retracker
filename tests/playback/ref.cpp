// ref in.mod out_dir rate seconds : each channel alone from OpenMPT, mono sum float; plus rows.txt (order pattern row frame)
#include <libopenmpt/libopenmpt.hpp>
#include <libopenmpt/libopenmpt_ext.hpp>
#include <fstream>
#include <iostream>
#include <vector>
#include <cstdlib>
int main(int c,char**a){ int sr=atoi(a[3]); double sec=atof(a[4]); std::string d=a[2];
 for(int ch=-1;;ch++){ std::ifstream f(a[1],std::ios::binary); std::ofstream nul("/dev/null"); openmpt::module_ext m(f,nul); int n=m.get_num_channels(); if(ch>=n)break;
  m.set_render_param(openmpt::module::RENDER_INTERPOLATIONFILTER_LENGTH,4); m.set_render_param(openmpt::module::RENDER_VOLUMERAMPING_STRENGTH,0); m.set_render_param(openmpt::module::RENDER_STEREOSEPARATION_PERCENT,100); m.ctl_set("render.resampler.emulate_amiga","0"); m.set_repeat_count(0);
  auto*i=static_cast<openmpt::ext::interactive*>(m.get_interface(openmpt::ext::interactive_id)); if(ch>=0) for(int k=0;k<n;k++) { if(getenv("KEEP")) { if(k!=ch) i->set_channel_volume(k,0.0); } else i->set_channel_mute_status(k,k!=ch); }
  std::ofstream o(ch<0?d+"/ref_rows.txt":d+"/ref_"+std::to_string(ch+1)+".f32",std::ios::binary); int B=ch<0?16:512; std::vector<float> l(B),r(B); long t=0; int pr=-1,po=-1; if(ch<0) std::cout<<"channels "<<n<<" duration "<<m.get_duration_seconds()<<"\n";
  while(t<(ch<0?2000:sec)*sr){ size_t g=m.read(sr,B,l.data(),r.data()); if(!g)break; if(ch<0){int q=m.get_current_row(),w=m.get_current_order(); if(q!=pr||w!=po){o<<w<<" "<<m.get_current_pattern()<<" "<<q<<" "<<t<<"\n";pr=q;po=w;}} else for(size_t k=0;k<g;k++){float s=l[k]+r[k];o.write((char*)&s,4);} t+=g; } } }
