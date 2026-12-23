using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// The check that an iterator can have <c>yield return</c> as its source.
/// </summary>
/// <remarks>
/// The rules have to allow what a real compiler writes, and refuse the same code with one mistake.
/// </remarks>
internal class IteratorFlowTests
{
	private const string State = "<>1__state";
	private const string Current = "<>2__current";

	[Test]
	public async Task WhatTheCompilerWritesIsAnIterator()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		using (Assert.Multiple())
		{
			foreach (string name in CompiledIterators.Names)
			{
				await Assert.That(iterators.Finish(name)).IsEqualTo((IteratorOutcome.Source, null)).Because(name);
				await Assert.That(IsMarked(iterators.GetClass(name))).IsTrue();
			}
		}
	}

	[Test]
	public async Task AnIteratorWithAFinallyBlockKeepsItsClass()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		(IteratorOutcome? outcome, string? problem) = iterators.Finish("Guarded");
		using (Assert.Multiple())
		{
			await Assert.That(outcome).IsEqualTo(IteratorOutcome.Class);
			await Assert.That(problem).IsEqualTo("it has exception handlers");
			await Assert.That(IsMarked(iterators.GetClass("Guarded"))).IsFalse().Because("the decompiler would hide the class");
		}
	}

	/// <summary>
	/// These two are the same for every iterator, so they need no machine code.
	/// </summary>
	[Test]
	public async Task CurrentAndResetAreThoseOfTheCompiler()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		int count = 0;
		using (Assert.Multiple())
		{
			foreach (MethodDefinition method in iterators.Classes.SelectMany(t => t.Methods).Where(m => m.Name!.Value.EndsWith(".get_Current", StringComparison.Ordinal) || m.Name.Value.EndsWith(".Reset", StringComparison.Ordinal)))
			{
				string[] expected = [.. method.CilMethodBody!.Instructions.Select(i => $"{i.OpCode} {i.Operand}")];
				bool isRebuilt = CompilerGeneratedBodies.TryRebuild(method, out _);

				await Assert.That(isRebuilt).IsTrue().Because(method.FullName);
				await Assert.That(method.CilMethodBody!.Instructions.Select(i => $"{i.OpCode} {i.Operand}")).IsEquivalentTo(expected, TUnit.Assertions.Enums.CollectionOrdering.Matching).Because(method.FullName);
				count++;
			}
			await Assert.That(count).IsEqualTo(3 * iterators.Classes.Count());
			await Assert.That(iterators.Classes.Select(t => t.Name!.Value.Split("__")[^1])).Contains(n => n.EndsWith(">d", StringComparison.Ordinal)).Because("a local function is one of them");
		}
	}

	[Test]
	public async Task OtherMethodsAreNoIterators()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		await Assert.That(iterators.Finish("NoIterator")).IsEqualTo(((IteratorOutcome?)null, (string?)null));
	}

	/// <summary>
	/// The class only stays hidden if nothing in it is a stub, except for the code of the iterator itself: that is an iterator without code.
	/// </summary>
	[Test]
	public async Task AStubDecidesWhatTheSourceIs()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		MethodDefinition start = iterators.GetStart("Steps");
		using (Assert.Multiple())
		{
			await Assert.That(IteratorFinisher.Finish(start, m => m != start, out _)).IsNull();
			await Assert.That(IteratorFinisher.Finish(start, m => m.Name != "MoveNext", out string? nothing)).IsEqualTo(IteratorOutcome.Stub);
			await Assert.That(nothing).IsNull();
			await Assert.That(IsMarked(iterators.GetClass("Steps"))).IsTrue();
			await Assert.That(IteratorFinisher.Finish(start, m => !m.IsConstructor, out string? problem)).IsEqualTo(IteratorOutcome.Class);
			await Assert.That(problem).IsEqualTo(".ctor is a stub");
		}
	}

	/// <summary>
	/// Every mistake is one that the decompiler would not see.
	/// </summary>
	[Test]
	public async Task MistakesAreRefused()
	{
		using (Assert.Multiple())
		{
			await Refuse("Steps", "does something while the iterator is Resumed", "an exception would not end the iterator", code => Remove(code, CompiledIterators.FindStore(code, State, -1)));
			await Refuse("Steps", "stores to <>1__state", "-2 is not the state of an iterator that runs", code => code[CompiledIterators.FindStore(code, State, -1) - 1].ReplaceWith(CilOpCodes.Ldc_I4, -2));
			await Refuse("Steps", "there is no case for state 7", "the iterator would never go on", code => code[CompiledIterators.FindStore(code, State, 1) - 1].ReplaceWith(CilOpCodes.Ldc_I4, 7));
			await Refuse("Steps", "while the iterator is Yielding", "the value has no state", code => Remove(code, CompiledIterators.FindStore(code, State, 1)));
			await Refuse("Steps", "while the iterator is Yielding", "something comes between the value and its state", code => code.InsertRange(CompiledIterators.FindStore(code, Current) + 1, [new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc, code.Owner.LocalVariables[0])]));
			await Refuse("Steps", "stores to <>1__state", "there is no value", code => Remove(code, CompiledIterators.FindStore(code, Current)));
			await Refuse("Steps", "returns 0 while the iterator is Yielded", "the caller would not get the value", code => code[CompiledIterators.FindStore(code, State, 1) + 1].ReplaceWith(CilOpCodes.Ldc_I4, 0));
			await Refuse("Steps", "returns 1 while the iterator is Running", "there is no value to return", code => code[^2].ReplaceWith(CilOpCodes.Ldc_I4, 1));
			await Refuse("Steps", "reads the state", "a local still has the state", code => code[CompiledIterators.FindStore(code, "<i>5__2", 0) - 1].ReplaceWith(CilOpCodes.Ldloc, code.Owner.LocalVariables[0]));
			await Refuse("Steps", "reads <>1__state", "the state is a value", code => code.InsertRange(CompiledIterators.FindStore(code, "<i>5__2", 0) - 1, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, code[CompiledIterators.FindStore(code, State)].Operand!), new(CilOpCodes.Pop)]));
			await Refuse("Steps", "reads <>2__current", "the last value is a value", code => code.InsertRange(CompiledIterators.FindStore(code, "<i>5__2", 0) - 1, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, code[CompiledIterators.FindStore(code, Current)].Operand!), new(CilOpCodes.Pop)]));
			await Refuse("Steps", "computes something", "the source has no name for the object with the states", code => code.InsertRange(CompiledIterators.FindStore(code, "<i>5__2", 0) - 1, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Pop)]));
			await Refuse("Steps", "before it has a value", "an iterator keeps its locals", code =>
			{
				CilLocalVariable local = new(code.Owner.LocalVariables[0].VariableType);
				code.Owner.LocalVariables.Add(local);
				code[CompiledIterators.FindStore(code, "<i>5__2", 0) - 1].ReplaceWith(CilOpCodes.Ldloc, local);
			});
			await Refuse("Steps", "is a reference to a place", "an iterator cannot have such a local", code => code.Owner.LocalVariables.Add(new CilLocalVariable(new ByReferenceTypeSignature(code.Owner.LocalVariables[0].VariableType))));
			await Refuse("Steps", "gets another value", "the local with the object can change", code => code.InsertRange(CompiledIterators.FindStore(code, "<i>5__2", 0) - 1, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, code.First(i => i.Operand is IFieldDescriptor { Name.Value: "<>4__this" }).Operand!), new(CilOpCodes.Stloc, code.Owner.LocalVariables[1])]));
		}
	}

	/// <summary>
	/// The decompiler would make a variable without a value of a field that it cannot follow.
	/// </summary>
	[Test]
	public async Task AnArgumentThatGoesNowhereIsRefused()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		CilInstructionCollection start = iterators.GetStart("Steps").CilMethodBody!.Instructions;
		int store = CompiledIterators.FindStore(start, "n");
		start.RemoveRange(store - 2, 3);
		(IteratorOutcome? outcome, string? problem) = iterators.Finish("Steps");
		CilInstructionCollection enumerator = iterators.GetClass("CountTo").Methods.Single(m => m.Name!.Value.EndsWith(".GetEnumerator", StringComparison.Ordinal) && m.Name != "System.Collections.IEnumerable.GetEnumerator").CilMethodBody!.Instructions;
		enumerator[CompiledIterators.FindStore(enumerator, "n") - 1].Operand = enumerator[CompiledIterators.FindStore(enumerator, "n")].Operand;
		(IteratorOutcome? second, string? secondProblem) = iterators.Finish("CountTo");
		using (Assert.Multiple())
		{
			await Assert.That((outcome, problem)).IsEqualTo((IteratorOutcome.Class, "nobody knows where n gets its value"));
			await Assert.That((second, secondProblem)).IsEqualTo((IteratorOutcome.Class, "nobody knows where n gets its value"));
		}
	}

	/// <summary>
	/// The start of a generic iterator creates an instance of the class with its own parameters.
	/// </summary>
	[Test]
	public async Task TheStartOfAGenericIteratorIsChecked()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		MethodDefinition start = iterators.GetStart("Generic");
		CilInstructionCollection code = start.CilMethodBody!.Instructions;
		string? before = IteratorStartRules.FindProblem(start, start.CilMethodBody);
		code[0].ReplaceWith(CilOpCodes.Ldc_I4, 1);
		string? after = IteratorStartRules.FindProblem(start, start.CilMethodBody);
		using (Assert.Multiple())
		{
			await Assert.That(code[1].Operand).IsTypeOf<MemberReference>();
			await Assert.That(before).IsNull();
			await Assert.That(after).IsNotNull();
		}
	}

	private static async Task Refuse(string name, string expected, string because, Action<CilInstructionCollection> change)
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		change(iterators.GetCode(name));
		(IteratorOutcome? outcome, string? problem) = iterators.Finish(name);
		await Assert.That(outcome).IsEqualTo(IteratorOutcome.Class).Because(because);
		await Assert.That(problem ?? "").Contains(expected).Because(because);
	}

	/// <summary>
	/// Removes the store of a number or null to a field of the object. Branches can lead to it, so the instructions stay as nothing.
	/// </summary>
	private static void Remove(CilInstructionCollection code, int store)
	{
		for (int i = store - 2; i <= store; i++)
		{
			code[i].ReplaceWithNop();
		}
	}

	private static bool IsMarked(TypeDefinition type)
	{
		return type.CustomAttributes.Any(a => a.Constructor?.DeclaringType?.Name == "CompilerGeneratedAttribute");
	}
}
