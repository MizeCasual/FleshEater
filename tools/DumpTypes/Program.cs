using Mono.Cecil;
using Mono.Cecil.Cil;
class P {
  static IEnumerable<TypeDefinition> All(IEnumerable<TypeDefinition> ts){foreach(var t in ts){yield return t;foreach(var n in All(t.NestedTypes))yield return n;}}
  static string Ins(Instruction i){var o=i.Operand as MemberReference;return o==null?(i.Operand==null?"":i.Operand.ToString()):o.FullName;}
  static void Main(string[] a){
    var asm = AssemblyDefinition.ReadAssembly(a[0]);
    var mode=a[1]; var pat=a[2].ToLowerInvariant(); var mpat = a.Length>3? a[3].ToLowerInvariant():"";
    var types = All(asm.MainModule.Types).ToList();

    // —— 全局单遍模式（必须放在外面，放进下面的逐类型循环会变成 O(n^2) 并卡死）——
    if (mode=="gref") {
      foreach (var tt in types) foreach (var mm in tt.Methods) { if(!mm.HasBody) continue;
        foreach (var ii in mm.Body.Instructions) { var oss=Ins(ii); if (oss.ToLowerInvariant().Contains(pat))
          Console.WriteLine($"{tt.FullName}::{mm.Name}({string.Join(",", mm.Parameters.Select(x=>x.ParameterType.Name))})  {ii.Offset:X4} {ii.OpCode.Name} {oss}"); } }
      return;
    }
    if (mode=="fsearch" || mode=="uifield") {
      foreach (var tt in types) { if (mode=="uifield" && !tt.FullName.StartsWith("EFT.UI")) continue;
        foreach (var f in tt.Fields) if (f.Name.ToLowerInvariant().Contains(pat)) Console.WriteLine($"F {tt.FullName}::{f.Name} : {f.FieldType.FullName}");
        foreach (var m in tt.Methods) if (m.Name.ToLowerInvariant().Contains(pat)) Console.WriteLine($"M {tt.FullName}::{m.Name}({string.Join(",",m.Parameters.Select(x=>x.ParameterType.Name))})"); }
      return;
    }
    if (mode=="uistr") {
      foreach (var tt in types) { if (!tt.FullName.StartsWith("EFT.UI")) continue;
        foreach (var mm in tt.Methods) { if(!mm.HasBody) continue;
          foreach (var ii in mm.Body.Instructions) { if (ii.OpCode.Code!=Code.Ldstr) continue; var sv=ii.Operand as string; if (sv==null) continue;
            if (sv.ToLowerInvariant().Contains(pat)) Console.WriteLine($"{tt.FullName}::{mm.Name}  \"{sv}\""); } } }
      return;
    }

    if (mode=="gstr") {
      foreach (var tt in types) foreach (var mm in tt.Methods) { if(!mm.HasBody) continue;
        foreach (var ii in mm.Body.Instructions) { if (ii.OpCode.Code!=Code.Ldstr) continue; var sv=ii.Operand as string; if (sv==null) continue;
          if (sv.ToLowerInvariant().Contains(pat)) Console.WriteLine($"{tt.FullName}::{mm.Name}  \"{sv}\""); } }
      return;
    }

    foreach (var t in types) {
      if (mode=="il") {
        if (!t.FullName.ToLowerInvariant().Contains(pat)) continue;
        foreach (var m in t.Methods) {
          if (mpat!="" && !m.Name.ToLowerInvariant().Contains(mpat)) continue;
          Console.WriteLine($"=== {t.FullName}::{m.Name}({string.Join(",",m.Parameters.Select(p=>p.ParameterType.Name))})");
          if (!m.HasBody) { Console.WriteLine("  <no body>"); continue; }
          foreach (var i in m.Body.Instructions) Console.WriteLine($"  {i.Offset:X4} {i.OpCode.Name,-10} {i.Operand}");
        }
      } else if (mode=="meta") {
        if (t.FullName != "<Module>") continue;
        Console.WriteLine("ASM "+asm.Name+" "+asm.Name.Version);
        foreach (var ca in asm.CustomAttributes) Console.WriteLine("ATTR "+ca.AttributeType.FullName+" "+string.Join(",",ca.ConstructorArguments.Select(x=>x.Value)));
      } else if (mode=="xref") {
        if (!t.FullName.ToLowerInvariant().Contains(pat)) continue;
        foreach (var m in t.Methods) {
          if (!m.HasBody) continue;
          foreach (var i in m.Body.Instructions) {
            var os = Ins(i);
            if (os.ToLowerInvariant().Contains(mpat)) {
              Console.WriteLine($"{t.FullName}::{m.Name}({string.Join(",",m.Parameters.Select(x=>x.ParameterType.Name))})  ->  {i.OpCode.Name} {os}");
              break;
            }
          }
        }
      } else if (mode=="names") {
        if (!t.FullName.ToLowerInvariant().Contains(pat)) continue;
        Console.WriteLine($"TYPE {t.FullName} : {t.BaseType?.FullName}");
      } else {
        if (!t.FullName.ToLowerInvariant().Contains(pat)) continue;
        Console.WriteLine($"TYPE {t.FullName} : {t.BaseType?.FullName}");
        foreach (var f in t.Fields) { if (f.HasConstant) Console.WriteLine($"  C {f.FieldType.Name} {f.Name} = {f.Constant}"); }
        foreach (var f in t.Fields) Console.WriteLine($"  F {f.FieldType.FullName} {f.Name}");
        foreach (var p in t.Properties) Console.WriteLine($"  P {p.PropertyType.FullName} {p.Name}");
        foreach (var m in t.Methods) Console.WriteLine($"  M {m.ReturnType.FullName} {m.Name}({string.Join(",",m.Parameters.Select(x=>x.ParameterType.Name))})");
      }
    }
  }
}
