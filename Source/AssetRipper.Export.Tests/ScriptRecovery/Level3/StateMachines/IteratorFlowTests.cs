using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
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

	/// <summary>
	/// The decompiler never says whether it has understood an iterator, but a compiler notices when it has not.
	/// </summary>
	[Test]
	public async Task TheSourceOfAllIteratorsCompiles()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		foreach (string name in CompiledIterators.Names)
		{
			iterators.Finish(name);
		}
		(string source, List<string> errors) = await iterators.Recompile();

		using (Assert.Multiple())
		{
			await Assert.That(errors).IsEmpty();
			await Assert.That(source).DoesNotContain("decompiler failed").And.DoesNotContain("Error near");
			foreach (string name in CompiledIterators.Names)
			{
				await Assert.That(source).DoesNotContain($"new _003C{name}_003Ed__").Because("it has yield return");
			}
		}
	}

	/// <summary>
	/// The decompiler only makes variables of the object if it finds the one place that creates it, before everything that uses it.
	/// </summary>
	[Test]
	public async Task TheObjectForTheVariablesIsCreatedOnceAndFirst()
	{
		using (Assert.Multiple())
		{
			await Refuse("OnlyArgument", "<>8__1 is used before it is created", "nothing creates it", code =>
			{
				int create = FindCreation(code);
				code[create - 1].ReplaceWithNop();
				code[create].ReplaceWithNop();
				code[create + 1].ReplaceWithNop();
			});
			await Refuse("OnlyArgument", "<>8__1 is used before it is created", "it is only created for some arguments", code =>
			{
				int create = FindCreation(code);
				TypeDefinition type = code.Owner.Owner!.DeclaringType!;
				code.InsertRange(create - 1, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, type.Fields.First(f => f.Name == "x")), new(CilOpCodes.Brfalse, new CilInstructionLabel(code[create + 2]))]);
			});
			await Refuse("OnlyArgument", "<>8__1 is created in several places", "there would be two of the same variable", code =>
			{
				int create = FindCreation(code);
				code.InsertRange(create + 2, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Newobj, code[create].Operand!), new(CilOpCodes.Stfld, code[create + 1].Operand!)]);
			});
			await Refuse("Scoped", "<>8__1 is used after it was cleared", "it is forgotten too early", code =>
			{
				int create = FindCreation(code);
				code.InsertRange(create + 2, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldnull), new(CilOpCodes.Stfld, code[create + 1].Operand!)]);
			});
		}

		static int FindCreation(CilInstructionCollection code)
		{
			return Enumerable.Range(1, code.Count - 2).First(i => code[i].OpCode.Code is CilCode.Newobj && code[i + 1].OpCode.Code is CilCode.Stfld && code[i + 1].Operand is IFieldDescriptor { Name.Value: "<>8__1" });
		}
	}

	/// <summary>
	/// <c>ref float place = ref speed;</c> is only possible in an iterator since C# 13, and the field is the same place anyway.
	/// </summary>
	[Test]
	public async Task AnIteratorHasNoReferences()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		iterators.Finish("Fade");
		(string before, _) = await iterators.Recompile(true);
		(string source, List<string> errors) = await iterators.Recompile();
		string[] fade = GetFade(source);

		using (Assert.Multiple())
		{
			await Assert.That(GetFade(before).Any(l => l.StartsWith("ref float ", StringComparison.Ordinal))).IsTrue().Because("the decompiler makes one of this code");
			await Assert.That(fade.Any(l => l.Contains("ref ", StringComparison.Ordinal))).IsFalse();
			await Assert.That(fade.Count(l => l.Contains("speed = ", StringComparison.Ordinal))).IsEqualTo(1);
			await Assert.That(errors).IsEmpty();
		}

		static string[] GetFade(string source)
		{
			string[] lines = [.. source.Split('\n').Select(l => l.Trim())];
			int start = Array.FindIndex(lines, l => l.Contains("IEnumerator Fade(", StringComparison.Ordinal));
			return lines[start..Array.FindIndex(lines, start, l => l.Contains(" Now()", StringComparison.Ordinal) && l.StartsWith("public", StringComparison.Ordinal))];
		}
	}

	/// <summary>
	/// Obfuscators and older compilers give these classes other names. Nothing here finds them then, but the decompiler converts them all the
	/// same, without any of the checks.
	/// </summary>
	[Test]
	public async Task AnIteratorWithAnotherNameIsShownAsItsClass()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		List<bool> shown = [];
		foreach (TypeDefinition type in iterators.Classes.ToArray())
		{
			// The attribute of the method has the old name as a text.
			foreach (MethodDefinition start in SourceNames.FindIterators(type).ToArray())
			{
				start.CustomAttributes.Remove(start.CustomAttributes.First(a => a.Constructor!.DeclaringType!.Name == "IteratorStateMachineAttribute"));
			}
			type.Name = $"renamed{shown.Count}";
			foreach (PropertyDefinition property in type.Properties)
			{
				property.Name = $"property{property.MetadataToken.Rid}";
			}
			shown.Add(UncheckedClasses.TryShow(type.Methods.Single(m => m.Name == "MoveNext"), m => true, t => false));
		}
		(string source, List<string> errors) = await iterators.Recompile();

		using (Assert.Multiple())
		{
			await Assert.That(shown).Contains(true).And.DoesNotContain(false);
			await Assert.That(iterators.Finish("Own")).IsEqualTo((null, null)).Because("only its name tells that it is an iterator");
			await Assert.That(source).DoesNotContain("yield ");
			await Assert.That(source).Contains("new renamed0");
			await Assert.That(errors.Where(e => !e.Contains("NullableAttribute", StringComparison.Ordinal))).IsEmpty().Because("only that attribute of newer compilers has no source");
		}
	}

	[Test]
	public async Task OnlyAClassThatTheDecompilerWouldConvertIsShown()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		TypeDefinition isChecked = iterators.GetClass("One");
		TypeDefinition isStub = iterators.GetClass("Steps");
		TypeDefinition isInHidden = iterators.GetClass("Own");
		TypeDefinition outer = isInHidden.DeclaringType!;
		bool stays = Show(isChecked, m => true, t => t == isChecked);
		bool staysToo = Show(isStub, m => m.Name != "Steps", t => false);
		bool withoutCode = Show(isInHidden, m => m.Name != "MoveNext", t => false);
		outer.CustomAttributes.Add(new CustomAttribute(isInHidden.CustomAttributes[0].Constructor, new CustomAttributeSignature()));

		using (Assert.Multiple())
		{
			await Assert.That(stays && staysToo && withoutCode).IsTrue();
			await Assert.That(IsMarked(isChecked)).IsTrue().Because("it may have yield return");
			await Assert.That(IsMarked(isStub)).IsTrue().Because("nothing shows that it is one if the method that starts it has no body");
			await Assert.That(IsMarked(isInHidden)).IsTrue();
			await Assert.That(Show(isInHidden, m => true, t => false)).IsFalse().Because("everything inside of a hidden class is hidden");
		}

		static bool Show(TypeDefinition type, Func<MethodDefinition, bool> isRecovered, Predicate<TypeDefinition> isChecked)
		{
			return UncheckedClasses.TryShow(type.Methods.Single(m => m.Name == "MoveNext"), isRecovered, isChecked);
		}
	}

	/// <summary>
	/// The recovery stores the state first. Without the order of the compiler, the variable would be set inside of the <c>try</c> block, and the
	/// <c>finally</c> block could not use it.
	/// </summary>
	[Test]
	[Arguments("Released", "<y>5__")]
	[Arguments("OverBoth", "<>7__wrap")]
	public async Task AVariableForTheFinallyBlockIsSetBeforeTheTryBlock(string name, string field)
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		CilInstructionCollection code = iterators.GetCode(name);
		int state = Enumerable.Range(0, code.Count).First(i => IsStore(code[i], State) && code[i - 1].IsLdcI4() && code[i - 1].GetLdcI4Constant() < -2);
		int variable = Enumerable.Range(0, state).Last(i => IsStore(code[i], field));
		await Assert.That(state).IsEqualTo(variable + 3).Because("that is how the compiler writes it");
		CilLocalVariable local = new(((IFieldDescriptor)code[variable].Operand!).Signature!.FieldType);
		code.Owner.LocalVariables.Add(local);
		// value; state = -3; this.variable = value;
		object stateField = code[state].Operand!;
		object variableField = code[variable].Operand!;
		int number = code[state - 1].GetLdcI4Constant();
		int first = variable;
		for (int needed = 2; needed > 0; first--)
		{
			needed += code[first - 1].GetStackPopCount(code.Owner) - code[first - 1].GetStackPushCount();
		}
		code[first].ReplaceWithNop();
		code[variable].ReplaceWith(CilOpCodes.Stloc, local);
		code[state - 2].ReplaceWithNop();
		code[state - 1].ReplaceWithNop();
		code[state].ReplaceWithNop();
		code.InsertRange(state + 1, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4, number), new(CilOpCodes.Stfld, stateField), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloc, local), new(CilOpCodes.Stfld, variableField)]);
		(IteratorOutcome? outcome, string? problem) = iterators.Finish(name);
		(_, List<string> errors) = await iterators.Recompile();

		using (Assert.Multiple())
		{
			await Assert.That((outcome, problem)).IsEqualTo((IteratorOutcome.Source, null));
			int stateNow = code.IndexOf(code.First(i => IsStore(i, State) && code[code.IndexOf(i) - 1].IsLdcI4() && code[code.IndexOf(i) - 1].GetLdcI4Constant() == number));
			await Assert.That(IsStore(code[stateNow - 3], field)).IsTrue();
			await Assert.That(errors.Where(e => !e.Contains("NullableAttribute", StringComparison.Ordinal))).IsEmpty();
		}

		static bool IsStore(CilInstruction instruction, string name)
		{
			return instruction.OpCode.Code is CilCode.Stfld && instruction.Operand is IFieldDescriptor { Name.Value: { } field } && field.StartsWith(name, StringComparison.Ordinal);
		}
	}

	/// <summary>
	/// The fields of the class always have a value, but the variables in the source do not.
	/// </summary>
	[Test]
	public async Task AVariableIsWrittenBeforeItIsRead()
	{
		using (Assert.Multiple())
		{
			await Refuse("Across", "is read before it has a value", "it is only read after the first value", code => RemoveStore(code, "<y>5__"));
			await Refuse("Structure", "is read before it has a value", "all of it is read at the end", code =>
			{
				while (code.Any(i => IsField(i, "<p>5__")))
				{
					int address = Enumerable.Range(0, code.Count).First(i => IsField(code[i], "<p>5__"));
					if (code[address].OpCode.Code is not CilCode.Ldflda)
					{
						break;
					}
					int store = Enumerable.Range(address, code.Count - address).First(i => code[i].OpCode.Code is CilCode.Stfld or CilCode.Stind_I4);
					for (int i = address - 1; i <= store; i++)
					{
						code[i].ReplaceWithNop();
					}
				}
			});
			await Refuse("Called", "is read before it has a value", "a method is called on it", code => RemoveStore(code, "<p>5__"));
			await Refuse("Released", "is read before it has a value", "the finally block reads it", code => RemoveStore(code, "<y>5__"));
		}

		static bool IsField(CilInstruction instruction, string name)
		{
			return instruction.Operand is IFieldDescriptor { Name.Value: { } field } && field.StartsWith(name, StringComparison.Ordinal);
		}

		static void RemoveStore(CilInstructionCollection code, string name)
		{
			int store = Enumerable.Range(0, code.Count).First(i => code[i].OpCode.Code is CilCode.Stfld && IsField(code[i], name));
			int needed = 0;
			for (int i = store; i >= 0; i--)
			{
				needed += code[i].GetStackPopCount(code.Owner) - code[i].GetStackPushCount();
				code[i].ReplaceWithNop();
				if (needed == 0)
				{
					return;
				}
			}
		}
	}

	/// <summary>
	/// One jump that does not reach its target would cost the whole assembly.
	/// </summary>
	[Test]
	public async Task AFinishedIteratorHasNoShortJumps()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		using (Assert.Multiple())
		{
			foreach (string name in CompiledIterators.Names)
			{
				iterators.Finish(name);
				await Assert.That(iterators.GetClass(name).Methods.Single(m => m.Name == "MoveNext").CilMethodBody!.Instructions.Where(i => i.OpCode.OperandType is CilOperandType.ShortInlineBrTarget)).IsEmpty().Because(name);
			}
		}
	}

	/// <summary>
	/// The class uses the object with the variables of the lambda expression, so the source has to show that one, too.
	/// </summary>
	[Test]
	public async Task AnIteratorThatIsDifferentKeepsItsClass()
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		CilInstructionCollection code = iterators.GetCode("Lambda");
		int resume = Enumerable.Range(0, code.Count).Last(i => code[i].OpCode.Code is CilCode.Stfld && code[i].Operand is IFieldDescriptor { Name.Value: State } && code[i - 1].GetLdcI4Constant() == -1) - 2;
		TypeDefinition type = iterators.GetClass("Lambda");
		code.InsertRange(resume + 1, [new(CilOpCodes.Ldfld, type.Fields.First(f => f.Name == "<>4__this")), new(CilOpCodes.Ldfld, type.DeclaringType!.Fields.First(f => f.Name == "count")), new(CilOpCodes.Pop), new(CilOpCodes.Ldarg_0)]);
		(IteratorOutcome? outcome, string? problem) = iterators.Finish("Lambda");
		(string source, List<string> errors) = await iterators.Recompile();

		using (Assert.Multiple())
		{
			await Assert.That(outcome).IsEqualTo(IteratorOutcome.Class);
			await Assert.That(problem!).Contains("while the iterator is Resumed");
			await Assert.That(IsMarked(type)).IsFalse().Because("the decompiler would hide the class");
			await Assert.That(source).Contains("new _003CLambda_003Ed__");
			await Assert.That(errors.Where(e => e.Contains("Lambda", StringComparison.Ordinal) || e.Contains("DisplayClass", StringComparison.Ordinal))).IsEmpty();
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
	/// The decompiler finds a <c>finally</c> block by the number in the state and does not see whether anything fits together.
	/// </summary>
	[Test]
	public async Task MistakesAroundATryBlockAreRefused()
	{
		using (Assert.Multiple())
		{
			await Refuse("Early", "returns 0 while the iterator is Running", "the finally block does not run at the end", code =>
			{
				int call = Enumerable.Range(0, code.Count).First(i => IsFinally(code[i]));
				code[call - 1].ReplaceWithNop();
				code[call].ReplaceWithNop();
			});
			await Refuse("Early", "(callvirt) does something", "the decompiler does not find the end of the block", code =>
			{
				CilInstruction call = code.First(IsFinally);
				call.ReplaceWith(CilOpCodes.Callvirt, call.Operand);
			});
			await Refuse("Early", "runs a finally block in state -1", "the iterator leaves the block without its end", code =>
			{
				int resume = Enumerable.Range(0, code.Count).Last(i => IsState(code, i, -3));
				code[resume - 1].ReplaceWith(CilOpCodes.Ldc_I4, -1);
			});
			await Refuse("Early", "nothing disposes it after an exception", "the finally block does not run after an exception", code => code.Owner.ExceptionHandlers.Clear());
			await Refuse("InLoop", "starts where it goes on after a value", "every round would leave the block and enter it again", code =>
			{
				int[] starts = [.. Enumerable.Range(0, code.Count).Where(i => IsState(code, i, -3))];
				CilInstruction first = code[starts[0] - 2];
				code[starts[1] - 2].ReplaceWith(CilOpCodes.Br, new CilInstructionLabel(first));
				code[starts[1] - 1].ReplaceWithNop();
				code[starts[1]].ReplaceWithNop();
			});
			await Refuse("Twice", "goes from state", "the second block has the state of the first one", code =>
			{
				int second = Enumerable.Range(0, code.Count).First(i => IsState(code, i, -4));
				code[second - 1].ReplaceWith(CilOpCodes.Ldc_I4, -5);
			});
			await RefuseOther("Early", "System.IDisposable.Dispose", "Dispose does something else in state 1", "the finally block does not run if nobody asks for more", code =>
			{
				int one = Enumerable.Range(0, code.Count).Last(i => code[i].IsLdcI4() && code[i].GetLdcI4Constant() == 1);
				code[one].ReplaceWith(CilOpCodes.Ldc_I4, 7);
			});
			await RefuseOther("Guarded", "System.IDisposable.Dispose", "Dispose does something else in state 1", "there is nothing left that the finally block could dispose", code =>
			{
				IFieldDescriptor enumerator = code.Owner.Owner!.DeclaringType!.Fields.First(f => f.Name!.Value.StartsWith("<>7__wrap", StringComparison.Ordinal));
				code.InsertRange(0, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldnull), new(CilOpCodes.Stfld, enumerator)]);
			});
			await RefuseOther("Nested", "System.IDisposable.Dispose", "Dispose does something else in state 2", "the outer block does not run if the inner one throws something", code =>
			{
				CilInstruction[] calls = [.. code.Where(i => i.OpCode.Code is CilCode.Call).OrderByDescending(i => ((IMethodDescriptor)i.Operand!).Name!.Value, StringComparer.Ordinal)];
				CilInstruction state = code.First(i => i.OpCode.Code is CilCode.Ldfld);
				CilInstruction end = new(CilOpCodes.Ret);
				CilInstruction inner = new(CilOpCodes.Ldarg_0);
				CilInstruction outer = new(CilOpCodes.Ldarg_0);
				List<CilInstruction> body = [];
				foreach ((int number, CilInstruction target) in new[] { (2, inner), (-4, inner), (1, outer), (-3, outer) })
				{
					body.AddRange([new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, state.Operand!), new(CilOpCodes.Ldc_I4, number), new(CilOpCodes.Beq, new CilInstructionLabel(target))]);
				}
				body.AddRange([new(CilOpCodes.Br, new CilInstructionLabel(end)), inner, new(CilOpCodes.Call, calls[0].Operand!), outer, new(CilOpCodes.Call, calls[1].Operand!), end]);
				code.Owner.ExceptionHandlers.Clear();
				code.Clear();
				code.AddRange(body);
			});
			await RefuseOther("Early", "<>m__Finally1", "goes from state -1 to state -3", "nobody knows which state comes after the block", code => code[1].ReplaceWith(CilOpCodes.Ldc_I4, -7));
			await RefuseOther("Early", "<>m__Finally1", "reads <>2__current", "the block uses the value", code => code.InsertRange(3, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, code.Owner.Owner!.DeclaringType!.Fields.First(f => f.Name == Current)), new(CilOpCodes.Pop)]));
		}

		static bool IsFinally(CilInstruction instruction)
		{
			return instruction.OpCode.Code is CilCode.Call && instruction.Operand is IMethodDescriptor { Name.Value: "<>m__Finally1" };
		}

		static bool IsState(CilInstructionCollection code, int index, int state)
		{
			return code[index].OpCode.Code is CilCode.Stfld && code[index].Operand is IFieldDescriptor { Name.Value: State } && code[index - 1].IsLdcI4() && code[index - 1].GetLdcI4Constant() == state;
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

	private static Task Refuse(string name, string expected, string because, Action<CilInstructionCollection> change)
	{
		return RefuseOther(name, "MoveNext", expected, because, change);
	}

	private static async Task RefuseOther(string name, string method, string expected, string because, Action<CilInstructionCollection> change)
	{
		CompiledIterators iterators = await CompiledIterators.Create();
		change(iterators.GetCode(name, method));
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
