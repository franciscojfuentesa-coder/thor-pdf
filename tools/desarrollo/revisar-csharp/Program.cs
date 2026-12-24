using Microsoft.CodeAnalysis; using Microsoft.CodeAnalysis.CSharp; using System.Text.RegularExpressions;
// Revisión semántica rápida del C# de THOR en Linux, sin Windows ni NuGet: detecta nombres, tipos y argumentos equivocados antes de
// gastar una compilación en GitHub. No reemplaza al CI (no compila el XAML ni ejecuta pruebas).
// Uso: revisar <raíz del repositorio> <carpeta con las DLL de una versión portable>
Check.Run(args[0], args[1]);

static class Check { static string s_dlls=""; public static void Run(string root,string dlls){ s_dlls=dlls; One(root,["ThorPdf.App","ThorPdf.Core","ThorPdf.Sandbox","ThorPdf.App.Tests"],true); One(root,["ThorPdf.Worker","ThorPdf.Core","ThorPdf.Engine.Tests","ThorPdf.Core.Tests"],false); }
 static void One(string root,string[] projects,bool app){
  var refs=Directory.GetFiles(s_dlls,"*.dll").Where(f=>!Path.GetFileName(f).StartsWith("ThorPdf")).Where(f=>{try{System.Reflection.AssemblyName.GetAssemblyName(f);return true;}catch{return false;}}).Select(f=>(MetadataReference)MetadataReference.CreateFromFile(f)).ToList();
  var opt=new CSharpParseOptions(LanguageVersion.Preview);
  var trees=new List<SyntaxTree>();
  foreach(var p in projects) foreach(var f in Directory.GetFiles(root+(p.EndsWith("Tests")?"/tests/":"/src/")+p,"*.cs",SearchOption.AllDirectories).Where(f=>!f.Contains("/obj/")&&!f.Contains("/bin/"))) trees.Add(CSharpSyntaxTree.ParseText((p.StartsWith("ThorPdf.App")?"":"using System.IO; ")+File.ReadAllText(f),opt,f));
  trees.Add(CSharpSyntaxTree.ParseText("global using System;global using System.Collections.Generic;global using System.Linq;global using System.Threading;global using System.Threading.Tasks;",opt,"g.cs"));
  trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"xunit.txt")),opt,"xunit.cs")); if(app){ var x=File.ReadAllText(root+"/src/ThorPdf.App/MainWindow.xaml"); x=Regex.Replace(x,@"(?s)<(DataTemplate|ControlTemplate)\b.*?</\1>",""); var f2=string.Join("",Regex.Matches(x,@"<([\w:.]+)\s[^<>]*?x:Name=""(\w+)""").Select(m=>$"internal {m.Groups[1].Value} {m.Groups[2].Value}=null!;"));
  trees.Add(CSharpSyntaxTree.ParseText("using System.Windows;using System.Windows.Controls;using System.Windows.Controls.Primitives;using System.Windows.Shapes; namespace ThorPdf.App; public partial class MainWindow:System.Windows.Window{void InitializeComponent(){} "+f2+"} public partial class App{ public void InitializeComponent(){} } ",opt,"x.g.cs")); }
  var c=CSharpCompilation.Create("t",trees,refs,new CSharpCompilationOptions(app?OutputKind.DynamicallyLinkedLibrary:OutputKind.ConsoleApplication,allowUnsafe:true,nullableContextOptions:NullableContextOptions.Enable));
  foreach(var d in c.GetDiagnostics().Where(d=>d.Severity==DiagnosticSeverity.Error)){ var s=d.GetMessage(); if(Regex.IsMatch(s,"Json.*(Context|Default)|JsonSerializerContext|Json'")||d.Id is "CS8795" or "CS0534" or "WPF0001" or "CS8805") continue; Console.WriteLine(Path.GetFileName(d.Location.SourceTree?.FilePath)+":"+(d.Location.GetLineSpan().StartLinePosition.Line+1)+" "+d.Id+" "+s);} Console.WriteLine("check done"); } }
