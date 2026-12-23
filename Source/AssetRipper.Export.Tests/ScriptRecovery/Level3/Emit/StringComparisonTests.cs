using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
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

	/// <summary>
	/// The code of <c>string.Equals</c>: the same object, null, the lengths, and then the characters as bytes.
	/// </summary>
	[Test]
	public async Task TheCodeOfAComparisonIsAnOperator()
	{
		EmissionFixture fixture = new();
		SampleGame game = fixture.Game;
		(ManagedField length, ManagedField character, ManagedMethod sequenceEqual) = AddMembers(game);
		TypeDefinition text = game.Model.StringType.Definition!;
		foreach (string name in (string[])["Equals", "op_Equality"])
		{
			MethodAttributes special = name == "Equals" ? 0 : MethodAttributes.SpecialName;
			ManagedMethod method = fixture.AddMethod(text, name, MethodAttributes.Public | MethodAttributes.Static | special, game.Boolean, game.Model.StringType, game.Model.StringType);
			fixture.Meanings[method] = new CalleeMeaning(Compare(method, 0, 2));
		}
		ManagedMethod run = fixture.AddMethod("Run", game.Boolean, game.Model.StringType, game.Model.StringType);
		ManagedMethod other = fixture.AddMethod("Other", game.Boolean, game.Model.StringType, game.Model.StringType);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Print(Compare(run, 1, 2))).IsEqualTo("return P_0 == P_1;");
			await Assert.That(fixture.FindReason(Compare(other, 1, 1))).IsNotNull().Because("it only compares a half of the characters");
		}

		LiftedMethod Compare(ManagedMethod method, int first, int size)
		{
			TermFactory terms = new(EngineLimits.Default);
			Term a = terms.Argument(first, game.Model.StringType);
			Term b = terms.Argument(first + 1, game.Model.StringType);
			return new LiftedMethod(method, terms, [],
			[
				Block(0, [], r => Choose(terms.Equal(a, b), 5, 1)),
				Block(1, [], r => Choose(terms.IsZero(a), 6, 2)),
				Block(2, [a], r => Choose(terms.IsZero(b), 6, 3)),
				Block(3, [a, b], r => Choose(terms.Equal(Length(r, a), Length(r, b)), 4, 6)),
				Block(4, [a, b], r => BlockExit.Return(r.Call(0, sequenceEqual, [terms.FieldAddress(a, character), terms.FieldAddress(b, character), terms.Scale(terms.SignExtend(Length(r, a), 64), (UInt128)size)]))),
				Block(5, [], r => BlockExit.Return(terms.Constant(1, 8))),
				Block(6, [], r => BlockExit.Return(terms.Constant(0, 8))),
			]);

			Term Length(EffectRecorder recorder, Term value)
			{
				return recorder.Load(terms.FieldAddress(value, length), game.Int32);
			}

			LiftedBlock Block(int index, Term[] nonNull, Func<EffectRecorder, BlockExit> lift)
			{
				Term[] known = [.. EntryFacts.GetNonNull(method, terms), .. nonNull];
				EffectRecorder recorder = new(terms, index, known, []);
				BlockExit exit = lift(recorder);
				return new LiftedBlock(index, 0, [], [.. known], [], [.. recorder.Effects], exit);
			}
		}

		static BlockExit Choose(Term condition, int whenTrue, int whenFalse)
		{
			return BlockExit.Branch(condition, new BlockEdge(whenTrue, []), new BlockEdge(whenFalse, []));
		}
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
