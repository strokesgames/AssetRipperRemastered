using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.StateMachines;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Lambda expressions with anonymous types, whose names no source can have.
/// </summary>
internal class AnonymousTypeRulesTests
{
	/// <summary>
	/// <c>var x = p =&gt; p.x;</c> needs C# 10, but as an argument the expression is fine.
	/// </summary>
	[Test]
	[Arguments("Named", 0, false, true)]
	[Arguments("Anonymous", 0, false, false)]
	[Arguments("Anonymous", 1, false, false)]
	[Arguments("Anonymous", 1, true, false)]
	public async Task ALambdaExpressionIsOnlyInALocalIfItsTypeHasAName(string name, int index, bool isKept, bool isAllowed)
	{
		MethodDefinition method = (await CompiledIterators.Create()).GetStart(name);
		CilInstruction[] code = [.. method.CilMethodBody!.Instructions];
		int create = Enumerable.Range(1, code.Length - 1).Where(i => code[i].OpCode.Code is CilCode.Newobj && code[i - 1].OpCode.Code is CilCode.Ldftn).ElementAt(index);
		CilMethodBody body = new();
		CilLocalVariable local = new(((IMethodDescriptor)code[create].Operand!).DeclaringType!.ToTypeSignature(method.DeclaringModule!.RuntimeContext));
		body.LocalVariables.Add(local);
		body.Instructions.AddRange([new(CilOpCodes.Ldnull), new(CilOpCodes.Ldftn, code[create - 1].Operand), new(CilOpCodes.Newobj, code[create].Operand)]);
		if (isKept)
		{
			// The compiler also has a static field for it.
			body.Instructions.AddRange([new(CilOpCodes.Dup), new(CilOpCodes.Stsfld, code.First(i => i.OpCode.Code is CilCode.Stsfld).Operand)]);
		}
		body.Instructions.AddRange([new(CilOpCodes.Stloc, local), new(CilOpCodes.Ret)]);

		using (Assert.Multiple())
		{
			await Assert.That(AnonymousTypeRules.FindProblem(method.CilMethodBody)).IsNull().Because("the compiler passes them on at once");
			await Assert.That(AnonymousTypeRules.FindProblem(body) is null).IsEqualTo(isAllowed);
		}
	}

	/// <summary>
	/// A stub returns null, and nobody can say which type that is.
	/// </summary>
	[Test]
	public async Task ALambdaExpressionWithoutCodeNeedsATypeWithAName()
	{
		CompiledIterators sample = await CompiledIterators.Create();
		MethodDefinition[] methods = [.. new[] { "Named", "Anonymous", "Inside" }.Select(sample.GetStart), .. sample.GetStart("Named").DeclaringType!.NestedTypes.SelectMany(t => t.Methods).Where(m => m.Name!.Value.Contains(">b__", StringComparison.Ordinal))];

		using (Assert.Multiple())
		{
			await Assert.That(Find(m => true)).IsEmpty();
			await Assert.That(Find(m => !m.Name!.Value.StartsWith("<Named>", StringComparison.Ordinal))).IsEmpty().Because("the type of that one is a number");
			await Assert.That(Find(m => !m.Name!.Value.StartsWith("<Anonymous>", StringComparison.Ordinal))).IsEquivalentTo(["Anonymous"]);
			// The inner one makes the outer one a stub, and that one the method.
			await Assert.That(Find(m => !IsInner(m)).Where(n => n[0] != '<')).IsEquivalentTo(["Inside"]);
			await Assert.That(Find(m => !IsInner(m)).Count(n => n[0] == '<')).IsEqualTo(1);
		}

		string[] Find(Predicate<MethodDefinition> isRecovered)
		{
			return [.. AnonymousTypeRules.FindUnusable(methods, isRecovered).Select(m => m.Name!.Value)];
		}

		static bool IsInner(MethodDefinition method)
		{
			return method.Name!.Value.StartsWith("<Inside>", StringComparison.Ordinal) && method.CilMethodBody!.Instructions.All(i => i.OpCode.Code is not CilCode.Ldftn);
		}
	}
}
