using dnlib.DotNet;

if (args.Length < 2)
{
    Console.WriteLine("usage: TypeDump <dll> <TypeName...> | -m <method substr> | -il <Type.Method substr> | -f <field/type substr>");
    return;
}
var module = ModuleDefMD.Load(args[0]);
if (args[1] == "-m")
{
    foreach (var t in module.GetTypes())
    foreach (var m in t.Methods.Where(m => m.Name.String.Contains(args[2])))
        Console.WriteLine($"{t.FullName}.{m.Name}");
    return;
}
if (args[1] == "-il")
{
    foreach (var t in module.GetTypes())
    foreach (var m in t.Methods.Where(m => m.HasBody && $"{t.Name}.{m.Name}".Contains(args[2])))
    {
        Console.WriteLine($"== {t.FullName}.{m.Name}");
        foreach (var i in m.Body.Instructions) Console.WriteLine($"  {i.OpCode} {i.Operand}");
    }
    return;
}
if (args[1] == "-f")
{
    foreach (var t in module.GetTypes())
    {
        if (t.Name.String.Contains(args[2])) Console.WriteLine($"type {t.FullName}");
        foreach (var f in t.Fields.Where(f => f.Name.String.Contains(args[2]))) Console.WriteLine($"{t.FullName}.{f.Name}");
    }
    return;
}
foreach (var t in module.GetTypes().Where(t => args.Skip(1).Contains(t.Name.String)))
{
    Console.WriteLine($"== {t.FullName} : {t.BaseType?.FullName} [{string.Join(", ", t.Interfaces.Select(i => i.Interface.Name))}]");
    foreach (var m in t.Methods.Where(m => m.IsPublic && !m.IsConstructor && !m.Name.StartsWith("get_") && !m.Name.StartsWith("set_")))
        Console.WriteLine($"  m {(m.IsStatic ? "static " : "")}{m.ReturnType.TypeName} {m.Name}({string.Join(", ", m.Parameters.Where(p => p.IsNormalMethodParameter).Select(p => p.Type.TypeName + " " + p.Name))})");
    foreach (var p in t.Properties) Console.WriteLine($"  p {p.PropertySig?.RetType.TypeName} {p.Name}");
    if (!t.IsEnum) foreach (var f in t.Fields.Where(f => !f.IsPrivate)) Console.WriteLine($"  f {(f.IsStatic ? "static " : "")}{f.FieldType.TypeName} {f.Name}");
}
foreach (var t in module.GetTypes().Where(t => t.IsEnum && args.Skip(1).Contains(t.Name.String)))
    Console.WriteLine("  " + string.Join(", ", t.Fields.Where(f => f.HasConstant).Select(f => $"{f.Name}={f.Constant.Value}")));
