namespace System.Windows {
 public class DependencyObject { public object GetValue(DependencyProperty p)=>null!; public void SetValue(DependencyProperty p,object v){} }
 public class PropertyMetadata { public PropertyMetadata(object o){} }
 public class DependencyProperty { public static DependencyProperty Register(string n,Type t,Type o,PropertyMetadata m)=>new(); }
 public class Window : DependencyObject { public object Owner=null!; }
 public class ResourceDictionary {}
 public class FrameworkElement : DependencyObject {}
 public struct Point {} public struct Size {}
 public class Application { public static Application Current=null!; public Threading.Dispatcher Dispatcher=null!; public Window MainWindow=null!; }
 public enum MessageBoxButton{OK} public enum MessageBoxImage{Information,Warning,Error}
 public class MessageBox { public static void Show(params object[] a){} }
}
namespace System.Windows.Threading { public class Dispatcher { public void BeginInvoke(Delegate d){} public bool CheckAccess()=>true; } }
namespace System.Windows.Media { public class Visual{} public struct Color{} public class Brush{} public class ImageSource{} }
namespace System.Windows.Input { public class KeyEventArgs{} public class CommandManager{} }
namespace Microsoft.Win32 { public class OpenFileDialog { public string Title="",Filter="",FileName="",DefaultExt="",InitialDirectory=""; public string[] FileNames=System.Array.Empty<string>(); public bool CheckFileExists,Multiselect; public bool? ShowDialog()=>false; public bool? ShowDialog(object o)=>false; } }
