using System;
using System.Linq;
using System.Collections.Generic;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

class PatchTonesSorted
{
    static void Main(string[] args)
    {
        ModuleDefMD mod = ModuleDefMD.Load(args[0]);
        var settings = mod.GetTypes().First(t => t.Name == "Settings");
        var cctor = settings.Methods.First(m => m.Name == ".cctor");
        var tonesField = settings.Fields.First(f => f.Name == "TONES_LIST");
        var ins = cctor.Body.Instructions;
        int start = -1;
        int st = -1;
        int newarrIdx = -1;
        for (int i = 0; i < ins.Count - 1; i++)
        {
            if (ins[i].OpCode == OpCodes.Ldc_I4 && ins[i].Operand is int &&
                (int)ins[i].Operand == 216 && ins[i + 1].OpCode == OpCodes.Newarr)
            { start = i; newarrIdx = i + 1; break; }
        }
        if (start < 0) throw new Exception("tones array start not found");
        for (int i = start; i < ins.Count; i++)
            if (ins[i].OpCode == OpCodes.Stsfld && ins[i].Operand == tonesField) { st = i; break; }
        if (st < 0) throw new Exception("stsfld not found");
        var strings = new List<string>();
        for (int i = start; i < st; i++)
            if (ins[i].OpCode == OpCodes.Ldstr) strings.Add((string)ins[i].Operand);
        Console.WriteLine("orig count=" + strings.Count);
        if (strings.Count != 216) throw new Exception("unexpected tone count");
        var sorted = new List<string>();
        foreach (var s in strings)
        {
            sorted.Add(s);
            if (s == "D032N") sorted.Add("D036N");
            if (s == "D032I") sorted.Add("D036I");
        }
        if (!sorted.Contains("D036N") || !sorted.Contains("D036I")) throw new Exception("insert failed");
        Console.WriteLine("new count=" + sorted.Count);
        var newarrType = ins[newarrIdx].Operand;
        for (int i = st; i >= start; i--) ins.RemoveAt(i);
        var block = new List<Instruction>();
        block.Add(Instruction.Create(OpCodes.Ldc_I4, sorted.Count));
        block.Add(Instruction.Create(OpCodes.Newarr, (ITypeDefOrRef)newarrType));
        for (int i = 0; i < sorted.Count; i++)
        {
            block.Add(Instruction.Create(OpCodes.Dup));
            block.Add(Instruction.Create(OpCodes.Ldc_I4, i));
            block.Add(Instruction.Create(OpCodes.Ldstr, sorted[i]));
            block.Add(Instruction.Create(OpCodes.Stelem_Ref));
        }
        block.Add(Instruction.Create(OpCodes.Stsfld, tonesField));
        for (int i = 0; i < block.Count; i++) ins.Insert(start + i, block[i]);
        cctor.Body.UpdateInstructionOffsets();
        mod.Write(args[1]);
        Console.WriteLine("sorted tones patched");
    }
}
