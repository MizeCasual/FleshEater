using Mono.Cecil;
using Mono.Cecil.Cil;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

class Sig
{
    static IEnumerable<TypeDefinition> All(IEnumerable<TypeDefinition> ts)
    {
        foreach (var t in ts)
        {
            yield return t;
            foreach (var n in All(t.NestedTypes)) yield return n;
        }
    }

    static string TA(TypeDefinition t)
    {
        var sb = new StringBuilder();
        if (t.IsPublic || t.IsNestedPublic) sb.Append("public ");
        else if (t.IsNestedPrivate) sb.Append("private ");
        else if (t.IsNestedFamily) sb.Append("protected ");
        else if (t.IsNestedAssembly) sb.Append("internal ");
        else sb.Append("(nonpublic) ");
        if (t.IsAbstract && t.IsSealed) sb.Append("static ");
        else { if (t.IsAbstract) sb.Append("abstract "); if (t.IsSealed) sb.Append("sealed "); }
        if (t.IsInterface) sb.Append("interface ");
        else if (t.IsEnum) sb.Append("enum ");
        else if (t.IsValueType) sb.Append("struct ");
        else sb.Append("class ");
        return sb.ToString();
    }

    static string FA(FieldDefinition f)
    {
        var sb = new StringBuilder();
        if (f.IsPublic) sb.Append("public ");
        else if (f.IsPrivate) sb.Append("private ");
        else if (f.IsFamily) sb.Append("protected ");
        else if (f.IsAssembly) sb.Append("internal ");
        else if (f.IsFamilyOrAssembly) sb.Append("protected internal ");
        else sb.Append("(other) ");
        if (f.IsStatic) sb.Append("static ");
        if (f.IsInitOnly) sb.Append("readonly ");
        if (f.IsLiteral) sb.Append("const ");
        return sb.ToString();
    }

    static string MA(MethodDefinition m)
    {
        var sb = new StringBuilder();
        if (m.IsPublic) sb.Append("public ");
        else if (m.IsPrivate) sb.Append("private ");
        else if (m.IsFamily) sb.Append("protected ");
        else if (m.IsAssembly) sb.Append("internal ");
        else if (m.IsFamilyOrAssembly) sb.Append("protected internal ");
        else sb.Append("(other) ");
        if (m.IsStatic) sb.Append("static ");
        if (m.IsAbstract) sb.Append("abstract ");
        else if (m.IsVirtual && !m.IsFinal) sb.Append("virtual ");
        else if (m.IsVirtual && m.IsFinal) sb.Append("sealed-override ");
        if (m.IsPInvokeImpl) sb.Append("extern ");
        return sb.ToString();
    }

    static string Params(MethodDefinition m) =>
        string.Join(", ", m.Parameters.Select(p => p.ParameterType.FullName + " " + p.Name));

    static void Main(string[] a)
    {
        var asm = AssemblyDefinition.ReadAssembly(a[0]);
        var mode = a[1];
        var pat = a[2].ToLowerInvariant();
        var mpat = a.Length > 3 ? a[3].ToLowerInvariant() : "";
        var types = All(asm.MainModule.Types).ToList();

        if (mode == "sig")
        {
            foreach (var t in types)
            {
                if (!t.FullName.ToLowerInvariant().Contains(pat)) continue;
                Console.WriteLine($"TYPE {TA(t)}{t.FullName} : {t.BaseType?.FullName}");
                foreach (var i in t.Interfaces) Console.WriteLine($"  IFACE {i.InterfaceType.FullName}");
                foreach (var f in t.Fields)
                {
                    if (mpat != "" && !f.Name.ToLowerInvariant().Contains(mpat)) continue;
                    Console.WriteLine($"  F {FA(f)}{f.FieldType.FullName} {f.Name}" + (f.HasConstant ? $" = {f.Constant}" : ""));
                }
                foreach (var p in t.Properties)
                {
                    if (mpat != "" && !p.Name.ToLowerInvariant().Contains(mpat)) continue;
                    var g = p.GetMethod; var s = p.SetMethod;
                    Console.WriteLine($"  P {p.PropertyType.FullName} {p.Name}  get:{(g == null ? "-" : MA(g).Trim())} set:{(s == null ? "-" : MA(s).Trim())}");
                }
                foreach (var m in t.Methods)
                {
                    if (mpat != "" && !m.Name.ToLowerInvariant().Contains(mpat)) continue;
                    Console.WriteLine($"  M {MA(m)}{m.ReturnType.FullName} {m.Name}({Params(m)})");
                }
            }
        }
        else if (mode == "il")
        {
            foreach (var t in types)
            {
                if (!t.FullName.ToLowerInvariant().Contains(pat)) continue;
                foreach (var m in t.Methods)
                {
                    if (mpat != "" && !m.Name.ToLowerInvariant().Contains(mpat)) continue;
                    Console.WriteLine($"=== {MA(m)}{t.FullName}::{m.Name}({Params(m)}) -> {m.ReturnType.FullName}");
                    if (!m.HasBody) { Console.WriteLine("  <no body>"); continue; }
                    foreach (var i in m.Body.Instructions)
                        Console.WriteLine($"  {i.Offset:X4} {i.OpCode.Name,-12} {i.Operand}");
                }
            }
        }
        else if (mode == "calls")
        {
            int hits = 0;
            foreach (var t in types)
            {
                if (mpat != "" && !t.FullName.ToLowerInvariant().Contains(mpat)) continue;
                foreach (var m in t.Methods)
                {
                    if (!m.HasBody) continue;
                    foreach (var i in m.Body.Instructions)
                    {
                        var mr = i.Operand as MemberReference;
                        string name = mr != null ? mr.Name : (i.Operand == null ? "" : i.Operand.ToString());
                        string decl = mr != null && mr.DeclaringType != null ? mr.DeclaringType.FullName : "";
                        if (!name.ToLowerInvariant().Contains(pat)) continue;
                        if (mpat != "" && !decl.ToLowerInvariant().Contains(mpat)) continue;
                        Console.WriteLine($"{t.FullName}::{m.Name}  [{i.Offset:X4} {i.OpCode.Name}] -> {decl}::{name}");
                        hits++;
                    }
                }
            }
            Console.WriteLine($"-- hits: {hits}");
        }
        else if (mode == "find")
        {
            int hits = 0;
            foreach (var t in types)
            {
                foreach (var f in t.Fields)
                    if (f.Name.ToLowerInvariant().Contains(pat)) { Console.WriteLine($"FIELD {FA(f)}{f.FieldType.FullName} {t.FullName}::{f.Name}"); hits++; }
                foreach (var p in t.Properties)
                    if (p.Name.ToLowerInvariant().Contains(pat)) { Console.WriteLine($"PROP  {p.PropertyType.FullName} {t.FullName}::{p.Name}  get:{(p.GetMethod == null ? "-" : MA(p.GetMethod).Trim())} set:{(p.SetMethod == null ? "-" : MA(p.SetMethod).Trim())}"); hits++; }
                foreach (var m in t.Methods)
                    if (m.Name.ToLowerInvariant().Contains(pat)) { Console.WriteLine($"METHOD {MA(m)}{m.ReturnType.FullName} {t.FullName}::{m.Name}({Params(m)})"); hits++; }
            }
            Console.WriteLine($"-- hits: {hits}");
        }
        else if (mode == "types")
        {
            int hits = 0;
            foreach (var t in types)
                if (t.FullName.ToLowerInvariant().Contains(pat)) { Console.WriteLine($"{TA(t)}{t.FullName} : {t.BaseType?.FullName}"); hits++; }
            Console.WriteLine($"-- hits: {hits}");
        }
        else Console.WriteLine("unknown mode: sig|il|calls|find|types");
    }
}
