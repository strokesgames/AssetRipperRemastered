using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// With link-time optimization, the comparison of two strings is a part of whoever compares them, down to a method that compares bytes.
/// </summary>
internal class StringComparisonTests
{
	private const int FirstCharacter = 20;
	private const MethodAttributes PublicStatic = MethodAttributes.Public | MethodAttributes.Static;

	private readonly EmissionFixture fixture = new();
	private readonly ManagedField length;
	private readonly ManagedField character;
	private readonly ManagedMethod sequenceEqual;

	/// <summary>
	/// Gives <see cref="string"/> its two ways to compare, both with the same code.
	/// </summary>
	public StringComparisonTests()
	{
		(length, character, sequenceEqual) = AddMembers(Game);
		foreach (string name in (string[])["Equals", "op_Equality"])
		{
			MethodAttributes special = name == "Equals" ? 0 : MethodAttributes.SpecialName;
			ManagedMethod method = fixture.AddMethod(Text.Definition!, name, PublicStatic | special, Game.Boolean, Text, Text);
			fixture.Meanings[method] = new CalleeMeaning(CreateComparison(method, 0, 2));
		}
	}

	private SampleGame Game => fixture.Game;

	private ManagedType Text => Game.Model.StringType;

	/// <summary>
	/// The code of <c>string.Equals</c>: the same object, null, the lengths, and then the characters as bytes.
	/// </summary>
	[Test]
	public async Task TheCodeOfAComparisonIsAnOperator()
	{
		ManagedMethod run = fixture.AddMethod("Run", Game.Boolean, Text, Text);
		ManagedMethod other = fixture.AddMethod("Other", Game.Boolean, Text, Text);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Print(CreateComparison(run, 1, 2))).IsEqualTo("return P_0 == P_1;");
			await Assert.That(fixture.FindReason(CreateComparison(other, 1, 1))).IsNotNull().Because("it only compares a half of the characters");
		}
	}

	[Test]
	public async Task TheOppositeOfAComparisonIsReturnedToo()
	{
		ManagedMethod run = fixture.AddMethod("Run", Game.Boolean, Text, Text);

		await Assert.That(fixture.Print(CreateComparison(run, 1, 2, true))).IsEqualTo("return !(P_0 == P_1);");
	}

	/// <summary>
	/// <c>a == b</c> and <c>a.Equals(b)</c> have the same code if a is known to be not null. Only the second one has checked it.
	/// </summary>
	/// <param name="isChecked">Whether the null check is there, or the caller has compared the text with null before.</param>
	[Test]
	[Arguments(true, "return P_0.Equals(P_1);")]
	[Arguments(false, "if (P_0 != null)\n{\nreturn P_0 == P_1;\n}\nreturn false;")]
	public async Task ANullCheckBeforeAComparisonBelongsToACall(bool isChecked, string expected)
	{
		ManagedMethod equals = fixture.AddMethod(Text.Definition!, "Equals", MethodAttributes.Public, Game.Boolean, Text);
		TermFactory own = new(EngineLimits.Default);
		fixture.Meanings[equals] = new CalleeMeaning(Create(equals, own, CompareKnown(equals, own, 0, own.Argument(0, Text), own.Argument(1, Text), false)));
		ManagedMethod run = fixture.AddMethod("Run", Game.Boolean, Text, Text);
		TermFactory terms = new(EngineLimits.Default);
		Term text = terms.Argument(1, Text);
		Term other = terms.Argument(2, Text);
		LiftedMethod lifted = isChecked
			? Create(run, terms, CompareKnown(run, terms, 0, text, other, true))
			: Create(run, terms, [Block(run, terms, 0, [], r => Choose(terms.IsZero(text), 6, 1)), .. CompareKnown(run, terms, 1, text, other, false)]);

		await Assert.That(fixture.Print(lifted)).IsEqualTo(expected);
	}

	/// <summary>
	/// If the text is null, the first comparison already tells the result of the second one. That path goes past its start.
	/// </summary>
	[Test]
	public async Task AChainOfComparisonsIsAChain()
	{
		ManagedMethod run = fixture.AddMethod("Run", Game.Boolean, Text);
		TermFactory terms = new(EngineLimits.Default);
		Term text = terms.Argument(1, Text);
		LiftedMethod lifted = Create(run, terms, [.. Compare(run, terms, 0, text, terms.StringLiteral("a"), 8, 4), .. Compare(run, terms, 4, text, terms.StringLiteral("b"), 8, 9), .. CreateReturns(run, terms, 8)]);

		await Assert.That(fixture.Print(lifted)).IsEqualTo("if (!(P_0 == \"a\"))\n{\nreturn P_0 == \"b\";\n}\nreturn true;");
	}

	/// <summary>
	/// The source has no null check of its own there. <c>text.Trim()</c> behind the comparison throws, and the compiler does it earlier.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ANullCheckBehindAComparisonCanBeAPartOfIt(bool isEarly)
	{
		await Assert.That(fixture.Print(CreateUse(isEarly, false, false))).IsEqualTo("if (P_0 == P_1)\n{\nreturn true;\n}\nP_0.Trim();\nreturn false;");
	}

	/// <summary>
	/// The path on which the text is null ends earlier in the machine code. That is only right if the body does nothing else before it.
	/// </summary>
	[Test]
	public async Task AnEarlyNullCheckMustBeTheNextOne()
	{
		GeneratedBody body = fixture.Generate(CreateUse(false, false, false));
		GeneratedBody bodyWithCall = fixture.Generate(CreateUse(false, true, false));
		GeneratedBody bodyWithOther = fixture.Generate(CreateUse(false, false, true));

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Check(CreateUse(true, false, false), body).IsAccepted).IsTrue();
			await Assert.That(fixture.Check(CreateUse(true, true, false), bodyWithCall).IsAccepted).IsFalse().Because("the call does not happen before the exception");
			await Assert.That(fixture.Check(CreateUse(true, false, true), bodyWithOther).IsAccepted).IsFalse().Because("a text that is null does not matter to the body");
			await Assert.That(fixture.FindReason(CreateUse(true, true, false))).IsNotNull();
			await Assert.That(fixture.FindReason(CreateUse(true, false, true))).IsNotNull();
		}
	}

	/// <summary>
	/// The caller knows that its text is not null. The only null check that is left is about the other one.
	/// </summary>
	/// <param name="isChecked">Whether the block before the comparison has really tested the text.</param>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task TheNullCheckOfAKnownArgumentIsMissing(bool isChecked)
	{
		ManagedMethod run = fixture.AddMethod("Run", Game.Boolean, Text, Text);
		TermFactory terms = new(EngineLimits.Default);
		Term text = terms.Argument(1, Text);
		Term other = terms.Argument(2, Text);
		LiftedMethod lifted = Create(run, terms,
		[
			Block(run, terms, 0, [], r => Choose(terms.IsZero(isChecked ? text : other), 6, 1)),
			Block(run, terms, 1, [text], r => Choose(terms.Equal(text, other), 5, 2)),
			Block(run, terms, 2, [text], r => Choose(terms.IsZero(other), 6, 3)),
			Block(run, terms, 3, [text, other], r => Choose(HaveSameLength(terms, r, text, other), 4, 6)),
			Block(run, terms, 4, [text, other], r => BlockExit.Return(HaveSameCharacters(terms, r, text, other, 2))),
			.. CreateReturns(run, terms, 5),
		]);

		if (isChecked)
		{
			await Assert.That(fixture.Print(lifted)).IsEqualTo("if (P_0 != null)\n{\nreturn P_0 == P_1;\n}\nreturn false;");
		}
		else
		{
			await Assert.That(fixture.Check(lifted, fixture.Generate(lifted)).Obligation).IsEqualTo(ProofObligation.EntryFacts);
		}
	}

	/// <summary>
	/// A comparison with a number before that of the texts looks like the start of the callee, but numbers cannot be its arguments.
	/// </summary>
	[Test]
	public async Task NumbersAreNoTexts()
	{
		ManagedMethod run = fixture.AddMethod("Run", Game.Boolean, Text, Game.Int32);
		TermFactory terms = new(EngineLimits.Default);
		Term isSame = terms.Equal(terms.Argument(2, Game.Int32), terms.Constant(5, 32));
		LiftedMethod lifted = Create(run, terms,
		[
			Block(run, terms, 0, [], r => Choose(isSame, 5, 1)),
			.. Compare(run, terms, 1, terms.Argument(1, Text), terms.StringLiteral("a"), 5, 6),
			.. CreateReturns(run, terms, 5),
		]);

		await Assert.That(fixture.Print(lifted)).IsEqualTo("if (P_1 != 5)\n{\nreturn P_0 == \"a\";\n}\nreturn true;");
	}

	/// <summary>
	/// <c>if (text == other) { return true; } text.Trim(); return false;</c>
	/// </summary>
	/// <param name="isEarly">Whether the comparison throws the exception that the call would throw for null.</param>
	/// <param name="hasCall">Whether another call comes before the one of the text.</param>
	/// <param name="usesOther">Whether the last argument is trimmed and not the text.</param>
	private LiftedMethod CreateUse(bool isEarly, bool hasCall, bool usesOther)
	{
		ManagedMethod trim = GetMethod(Text.Definition!, "Trim", MethodAttributes.Public, null);
		ManagedMethod call = GetMethod(Game.FindMethod("Unit", "Attack").Owner.Definition!, "Report", PublicStatic, null);
		ManagedMethod run = GetMethod(Game.FindMethod("Unit", "Attack").Owner.Definition!, "Use", PublicStatic, Game.Boolean, Text, Text, Text);
		TermFactory terms = new(EngineLimits.Default);
		Term text = terms.Argument(0, Text);
		Term other = terms.Argument(1, Text);
		Term used = usesOther ? terms.Argument(2, Text) : text;
		// The two returns have the same numbers in both forms, so that a body can be compared with the other one.
		LiftedBlock[] common =
		[
			Block(run, terms, 0, [], r => Choose(terms.Equal(text, other), 1, 2)),
			Block(run, terms, 1, [], r => BlockExit.Return(terms.Constant(1, 8))),
			Block(run, terms, 2, [], r => Choose(terms.IsZero(isEarly ? other : text), 3, 4)),
			Block(run, terms, 3, [], r =>
			{
				if (hasCall)
				{
					r.Call(0, call, []);
				}
				r.CheckNotNull(0, used);
				r.Call(0, trim, [used]);
				return BlockExit.Return(terms.Constant(0, 8));
			}),
		];
		if (isEarly)
		{
			return Create(run, terms,
			[
				.. common,
				Block(run, terms, 4, [other], r =>
				{
					r.CheckNotNull(0, text);
					return Choose(HaveSameLength(terms, r, text, other), 5, 3);
				}),
				Block(run, terms, 5, [text, other], r => Choose(terms.Truncate(HaveSameCharacters(terms, r, text, other, 2), 1), 1, 3)),
			]);
		}
		return Create(run, terms,
		[
			.. common,
			Block(run, terms, 4, [text], r => Choose(terms.IsZero(other), 3, 5)),
			Block(run, terms, 5, [text, other], r => Choose(HaveSameLength(terms, r, text, other), 6, 3)),
			Block(run, terms, 6, [text, other], r => Choose(terms.Truncate(HaveSameCharacters(terms, r, text, other, 2), 1), 1, 3)),
		]);
	}

	private ManagedMethod GetMethod(TypeDefinition type, string name, MethodAttributes attributes, ManagedType? returnType, params ManagedType[] parameters)
	{
		return type.Methods.FirstOrDefault(m => m.Name == name) is { } method ? Game.Model.GetManagedMethod(method) : fixture.AddMethod(type, name, attributes, returnType, parameters);
	}

	/// <summary>
	/// A method that only compares two of its arguments.
	/// </summary>
	private LiftedMethod CreateComparison(ManagedMethod method, int first, int size, bool isOpposite = false)
	{
		TermFactory terms = new(EngineLimits.Default);
		Term a = terms.Argument(first, Text);
		Term b = terms.Argument(first + 1, Text);
		return Create(method, terms,
		[
			Block(method, terms, 0, [], r => Choose(terms.Equal(a, b), 5, 1)),
			Block(method, terms, 1, [], r => Choose(terms.IsZero(a), 6, 2)),
			Block(method, terms, 2, [a], r => Choose(terms.IsZero(b), 6, 3)),
			Block(method, terms, 3, [a, b], r => Choose(HaveSameLength(terms, r, a, b), 4, 6)),
			Block(method, terms, 4, [a, b], r =>
			{
				Term result = HaveSameCharacters(terms, r, a, b, size);
				return BlockExit.Return(isOpposite ? terms.ZeroExtend(terms.Not(terms.Truncate(result, 1)), 8) : result);
			}),
			Block(method, terms, 5, [], r => BlockExit.Return(terms.Constant(isOpposite ? 0u : 1, 8))),
			Block(method, terms, 6, [], r => BlockExit.Return(terms.Constant(isOpposite ? 1u : 0, 8))),
		]);
	}

	/// <summary>
	/// The code of <c>a.Equals(b)</c>, where a is not null.
	/// </summary>
	private LiftedBlock[] CompareKnown(ManagedMethod method, TermFactory terms, int index, Term a, Term b, bool isChecked)
	{
		return
		[
			Block(method, terms, index, isChecked ? [] : [a], r =>
			{
				if (isChecked)
				{
					r.CheckNotNull(0, a);
				}
				return Choose(terms.Equal(a, b), index + 4, index + 1);
			}),
			Block(method, terms, index + 1, [a], r => Choose(terms.IsZero(b), index + 5, index + 2)),
			Block(method, terms, index + 2, [a, b], r => Choose(HaveSameLength(terms, r, a, b), index + 3, index + 5)),
			Block(method, terms, index + 3, [a, b], r => BlockExit.Return(HaveSameCharacters(terms, r, a, b, 2))),
			.. CreateReturns(method, terms, index + 4),
		];
	}

	/// <summary>
	/// Four blocks that compare a text with a constant one, which needs no null check.
	/// </summary>
	private LiftedBlock[] Compare(ManagedMethod method, TermFactory terms, int index, Term text, Term constant, int whenTrue, int whenFalse)
	{
		return
		[
			Block(method, terms, index, [], r => Choose(terms.Equal(text, constant), whenTrue, index + 1)),
			Block(method, terms, index + 1, [], r => Choose(terms.IsZero(text), whenFalse, index + 2)),
			Block(method, terms, index + 2, [text], r => Choose(HaveSameLength(terms, r, text, constant), index + 3, whenFalse)),
			Block(method, terms, index + 3, [text], r => Choose(terms.Truncate(HaveSameCharacters(terms, r, text, constant, 2), 1), whenTrue, whenFalse)),
		];
	}

	/// <summary>
	/// <c>return true;</c> and <c>return false;</c>
	/// </summary>
	private static LiftedBlock[] CreateReturns(ManagedMethod method, TermFactory terms, int index)
	{
		return
		[
			Block(method, terms, index, [], r => BlockExit.Return(terms.Constant(1, 8))),
			Block(method, terms, index + 1, [], r => BlockExit.Return(terms.Constant(0, 8))),
		];
	}

	private Term HaveSameLength(TermFactory terms, EffectRecorder recorder, Term a, Term b)
	{
		return terms.Equal(recorder.Load(terms.FieldAddress(a, length), Game.Int32), recorder.Load(terms.FieldAddress(b, length), Game.Int32));
	}

	private Term HaveSameCharacters(TermFactory terms, EffectRecorder recorder, Term a, Term b, int size)
	{
		Term count = terms.SignExtend(recorder.Load(terms.FieldAddress(a, length), Game.Int32), 64);
		return recorder.Call(0, sequenceEqual, [terms.FieldAddress(a, character), terms.FieldAddress(b, character), terms.Scale(count, (UInt128)size)])!;
	}

	private static LiftedMethod Create(ManagedMethod method, TermFactory terms, LiftedBlock[] blocks)
	{
		return new LiftedMethod(method, terms, [], [.. blocks]);
	}

	private static LiftedBlock Block(ManagedMethod method, TermFactory terms, int index, Term[] nonNull, Func<EffectRecorder, BlockExit> lift)
	{
		Term[] known = [.. EntryFacts.GetNonNull(method, terms), .. nonNull];
		EffectRecorder recorder = new(terms, index, known, []);
		BlockExit exit = lift(recorder);
		return new LiftedBlock(index, 0, [], [.. known], [], [.. recorder.Effects], exit);
	}

	private static BlockExit Choose(Term condition, int whenTrue, int whenFalse)
	{
		return BlockExit.Branch(condition, new BlockEdge(whenTrue, []), new BlockEdge(whenFalse, []));
	}

	/// <summary>
	/// The parameter wants the address of a byte, and only the first character of a string can take its place.
	/// </summary>
	[Test]
	public async Task TheFirstCharacterOfAStringIsPassedAsAByte()
	{
		LifterHarness harness = new(NativePlatform.Windows);
		SampleGame game = harness.Game;
		(_, ManagedField character, ManagedMethod sequenceEqual) = AddMembers(game);
		harness.Binary.AddMethod(sequenceEqual);
		ManagedMethod run = harness.AddStaticMethod("Run", game.Boolean, game.Model.StringType, game.Model.StringType);
		LiftedMethod lifted = Lift(FirstCharacter);
		Effect call = lifted.Blocks[0].Effects.Single();

		using (Assert.Multiple())
		{
			await Assert.That(call.Method).IsSameReferenceAs(sequenceEqual);
			await Assert.That(call.Arguments[0]).IsSameReferenceAs(harness.Terms.FieldAddress(harness.Terms.Argument(0, game.Model.StringType), character));
			await Assert.That(call.Arguments[1]).IsSameReferenceAs(harness.Terms.FieldAddress(harness.Terms.Argument(1, game.Model.StringType), character));
			await Assert.That(FindReason(FirstCharacter + 1)).IsNotNull().Because("a character has two bytes");
			await Assert.That(FindReason(FirstCharacter - 4)).IsNotNull().Because("that is the length");
		}

		LiftedMethod Lift(int offset)
		{
			return harness.Lift(run, c =>
			{
				c.add(rcx, offset);
				c.add(rdx, offset);
				c.mov(r8d, 4);
				c.xor(r9d, r9d);
				c.jmp(harness.Binary.GetAddress(sequenceEqual)!.Value);
			});
		}

		StubReason? FindReason(int offset)
		{
			try
			{
				Lift(offset);
				return null;
			}
			catch (StubException exception)
			{
				return exception.Reason;
			}
		}
	}

	/// <summary>
	/// The two fields of <see cref="string"/> and <c>internal static bool SpanHelpers.SequenceEqual(ref byte, ref byte, ulong)</c>.
	/// </summary>
	private static (ManagedField Length, ManagedField Character, ManagedMethod SequenceEqual) AddMembers(SampleGame game)
	{
		ModuleDefinition core = game.GetCore();
		TypeDefinition text = game.Model.StringType.Definition!;
		text.AddField("_stringLength", core.CorLibTypeFactory.Int32);
		text.AddField("_firstChar", core.CorLibTypeFactory.Char);
		foreach (FieldDefinition field in text.Fields)
		{
			field.IsPrivate = true;
		}
		TypeDefinition helpers = core.AddType("System", "SpanHelpers");
		helpers.IsPublic = false;
		ManagedType reference = game.Model.GetByReferenceType(game.Model.GetManagedType(core.CorLibTypeFactory.Byte, null, []));
		MethodDefinition method = helpers.AddMethod("SequenceEqual", MethodAttributes.Public | MethodAttributes.Static, core.CorLibTypeFactory.Boolean, reference.Signature, reference.Signature, core.CorLibTypeFactory.UInt64);
		return (game.Model.GetManagedField(game.Model.StringType, text.Fields[0]), game.Model.GetManagedField(game.Model.StringType, text.Fields[1]), game.Model.GetManagedMethod(method));
	}
}
