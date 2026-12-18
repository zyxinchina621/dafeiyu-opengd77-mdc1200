using System;
using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

class Patch
{
    static void Main(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("usage: Patch in.exe out.exe"); return; }
        ModuleDefMD mod = ModuleDefMD.Load(args[0]);
        var type = mod.GetTypes().First(t => t.FullName == "DMR.CSVEML");
        var method = type.Methods.First(m => m.Name == "Insertstring");
        var settings = mod.GetTypes().First(t => t.Name == "Settings");
        var sm23 = settings.Methods.First(m => m.Name == "smethod_23");
        var codeplugField = type.Fields.First(f => f.Name == "Codeplug");
        Console.WriteLine("patching " + method.FullName + " static=" + method.IsStatic + " params=" + method.Parameters.Count);
        var body = new CilBody();
        var cor = mod.CorLibTypes;
        body.InitLocals = true;
        var arr = new Local(new SZArraySig(cor.Byte)); body.Variables.Add(arr); // 0
        var b = new Local(cor.Byte); body.Variables.Add(b); // 1
        var i = new Local(cor.Int32); body.Variables.Add(i); // 2
        var ins = body.Instructions;
        ins.Add(Instruction.Create(OpCodes.Ldarg, method.Parameters[1]));
        ins.Add(Instruction.Create(OpCodes.Call, sm23));
        ins.Add(Instruction.Create(OpCodes.Stloc, arr));
        ins.Add(Instruction.Create(OpCodes.Ldc_I4_0));
        ins.Add(Instruction.Create(OpCodes.Stloc, i));
        var loop = Instruction.Create(OpCodes.Ldloc, i);
        ins.Add(loop);
        ins.Add(Instruction.Create(OpCodes.Ldarg, method.Parameters[2]));
        var end = Instruction.Create(OpCodes.Ret);
        ins.Add(Instruction.Create(OpCodes.Bge, end));
        ins.Add(Instruction.Create(OpCodes.Ldloc, i));
        ins.Add(Instruction.Create(OpCodes.Ldloc, arr));
        ins.Add(Instruction.Create(OpCodes.Ldlen));
        ins.Add(Instruction.Create(OpCodes.Conv_I4));
        var take = Instruction.Create(OpCodes.Ldloc, arr);
        ins.Add(Instruction.Create(OpCodes.Blt, take));
        ins.Add(Instruction.Create(OpCodes.Ldarg, method.Parameters[3]));
        var assign = Instruction.Create(OpCodes.Stloc, b);
        ins.Add(Instruction.Create(OpCodes.Br, assign));
        ins.Add(take);
        ins.Add(Instruction.Create(OpCodes.Ldloc, i));
        ins.Add(Instruction.Create(OpCodes.Ldelem_U1));
        ins.Add(assign);
        ins.Add(Instruction.Create(OpCodes.Ldsfld, codeplugField));
        ins.Add(Instruction.Create(OpCodes.Ldarg, method.Parameters[0]));
        ins.Add(Instruction.Create(OpCodes.Ldloc, i));
        ins.Add(Instruction.Create(OpCodes.Add));
        ins.Add(Instruction.Create(OpCodes.Ldloc, b));
        ins.Add(Instruction.Create(OpCodes.Stelem_I1));
        ins.Add(Instruction.Create(OpCodes.Ldloc, i));
        ins.Add(Instruction.Create(OpCodes.Ldc_I4_1));
        ins.Add(Instruction.Create(OpCodes.Add));
        ins.Add(Instruction.Create(OpCodes.Stloc, i));
        ins.Add(Instruction.Create(OpCodes.Br, loop));
        ins.Add(end);
        body.MaxStack = 5;
        body.UpdateInstructionOffsets();
        method.Body = body;
        mod.Write(args[1]);
        Console.WriteLine("written " + args[1]);
    }
}
