using System;
using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

class Dump
{
    static void Main(string[] args)
    {
        string path = args[0];
        ModuleDefMD mod = ModuleDefMD.Load(path);
        if (args.Length == 1)
        {
            foreach (var t in mod.GetTypes())
                Console.WriteLine("TYPE " + t.FullName);
            return;
        }
        string needle = args[1].ToLowerInvariant();
        int max = args.Length > 2 ? int.Parse(args[2]) : 20;
        int shown = 0;
        foreach (var t in mod.GetTypes())
        {
            foreach (var m in t.Methods)
            {
                if (m.Name.ToString().ToLowerInvariant().Contains(needle))
                {
                    Console.WriteLine("=== " + t.FullName + "::" + m.FullName);
                    if (m.HasBody)
                    {
                        foreach (var ins in m.Body.Instructions)
                            Console.WriteLine("  " + ins);
                    }
                    shown++;
                    if (shown >= max) return;
                }
            }
        }
    }
}
