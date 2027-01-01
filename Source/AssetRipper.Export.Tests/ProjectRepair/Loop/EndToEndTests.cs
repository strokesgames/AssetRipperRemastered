using AsmResolver.DotNet;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Repairs an export with a real C# compiler and compares the instructions of all methods.
/// </summary>
[NotInParallel(nameof(ExportedGame))]
internal class EndToEndTests
{
	/// <summary>
	/// A type of the editor that the game does not have. It makes the name Func ambiguous.
	/// </summary>
	private const string EditorLibrary = "namespace UnityEngine { public class Func<T1, T2> { } public class Editor { } }";

	[Test]
	public async Task ErrorsOfTheCompilerAreRepairedAndTheOtherMethodsKeepTheirInstructions()
	{
		using ExportedGame game = await ExportedGame.Create();
		string before = game.Read(ExportedGame.DoorFile);
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		string[] references = [Path.Combine(runtime, "System.Runtime.dll"), Path.Combine(runtime, "System.Private.CoreLib.dll"), typeof(UnityEngine.Object).Assembly.Location];
		string editor = Path.Combine(game.Folder, "Editor");
		await Assert.That(await SourceCompiler.Compile(EditorLibrary, references, editor, "Editor")).IsEmpty();
		FakeRepair fullName = new("FullName", RepairLevel.Spelling, "CS0104", place =>
		{
			if (place.Node.AncestorsAndSelf.OfType<SimpleType>().FirstOrDefault() is not { } type)
			{
				return null;
			}
			type.ReplaceWith(new MemberType(new SimpleType("System"), type.Identifier!, type.TypeArguments.Select(argument => (AstType)argument.Clone())));
			return new RepairChange(RepairEffect.SameCode, "The full name is written.", []);
		});

		ProjectRepairResult result = game.Repair((files, _) => new SdkScriptCompiler(files, [.. references, Path.Combine(editor, "Editor.dll")], "9.0"), [fullName, FakeRepair.EmptyBody()], new InstructionCheck(Path.Combine(game.RepairFolder, "Game")));

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles);
			await Assert.That(string.Join('\n', result.Changes.Select(change => $"{change.Code} {change.Repair} {change.Member} {change.Logic}"))).IsEqualTo("CS0104 FullName Add(int) Same");
			await Assert.That(result.Logic.UntouchedDifferent).IsEqualTo(0);
			await Assert.That(result.Logic.UntouchedSame).IsGreaterThan(6);
			await Assert.That(result.Logic.Emptied).IsEqualTo(0);
			await Assert.That(game.Read(ExportedGame.DoorFile)).IsEqualTo(before.Replace("public Func<", "public System.Func<"));
		}
	}

	/// <summary>
	/// The linker has removed the operator <c>!=</c>, and C# wants it back. With it, two references that are only compared as objects would call the
	/// operator of the game, and nothing would say so.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AnAddedOperatorNeverChangesAComparisonWithoutAWord(bool knowsComparisons)
	{
		SmallGame small = await SmallGame.Export("""
			namespace Game
			{
				public class Door : UnityEngine.MonoBehaviour
				{
					public bool Has(Token t) { return (object)t != null; }
					public bool IsOther(Token a, Token b) { return (object)a != (object)b; }
					public bool IsSame(Token a, Token b) { return a == b; }
				}
				public class Token
				{
					public int id;
					public static bool operator ==(Token a, Token b) { return a.id == b.id; }
					public static bool operator !=(Token a, Token b) { return a.id != b.id; }
				}
			}
			""", edit: module =>
		{
			TypeDefinition token = module.TopLevelTypes.Single(type => type.Name == "Token");
			token.Methods.Remove(token.Methods.Single(method => method.Name == "op_Inequality"));
		});
		using ExportedGame game = await ExportedGame.Create(small);
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		string[] references = [Path.Combine(runtime, "System.Runtime.dll"), Path.Combine(runtime, "System.Private.CoreLib.dll"), typeof(UnityEngine.Object).Assembly.Location];
		IScriptRepair[] repairs = [.. ScriptRepairs.All.Where(repair => knowsComparisons || repair is not ReferenceComparisonRepair)];

		ProjectRepairResult result = game.Repair((files, _) => new SdkScriptCompiler(files, references, "9.0"), repairs, new InstructionCheck(Path.Combine(game.RepairFolder, "Game")));

		string text = game.Read(ExportedGame.DoorFile);
		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles).Because(result.Message);
			await Assert.That(result.Changes.Select(change => change.Repair)).Contains("MissingMember");
			await Assert.That(result.DifferentMethods).IsEmpty();
			await Assert.That(result.Logic.Emptied).IsEqualTo(knowsComparisons ? 0 : 2).Because("a method that nothing keeps as it was is emptied and named");
			await Assert.That(text).Contains("return a == b;");
			if (knowsComparisons)
			{
				await Assert.That(text).Contains("(object)t != null").And.Contains("(object)a != (object)b");
			}
			else
			{
				await Assert.That(result.Message).Contains("2 methods had to be emptied");
			}
		}
	}

	/// <summary>
	/// The comparison can call a method different that no repair has touched. The project needs the added <c>!=</c>, so a method must not lose its
	/// code for it only because it compares two numbers.
	/// </summary>
	/// <remarks>
	/// Another method of the game uses <c>==</c>, so the operators cannot simply go, and the scripts do not compile without the added one.
	/// </remarks>
	[Test]
	public async Task AnAddedOperatorIsNotTheReasonForAMethodThatOnlyComparesNumbers()
	{
		SmallGame small = await SmallGame.Export("""
			namespace Game
			{
				public class Door : UnityEngine.MonoBehaviour
				{
					public bool Differs(int a, int b) { return a != b; }
					public bool IsWide(int a) { return a != 3; }
					public bool IsSame(Token a, Token b) { return a == b; }
				}
				public class Token
				{
					public int id;
					public static bool operator ==(Token a, Token b) { return a.id == b.id; }
					public static bool operator !=(Token a, Token b) { return a.id != b.id; }
				}
			}
			""", edit: module =>
		{
			TypeDefinition token = module.TopLevelTypes.Single(type => type.Name == "Token");
			token.Methods.Remove(token.Methods.Single(method => method.Name == "op_Inequality"));
		});
		using ExportedGame game = await ExportedGame.Create(small);
		string before = game.Read(ExportedGame.DoorFile);
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		string[] references = [Path.Combine(runtime, "System.Runtime.dll"), Path.Combine(runtime, "System.Private.CoreLib.dll"), typeof(UnityEngine.Object).Assembly.Location];

		ProjectRepairResult result = game.Repair((files, _) => new SdkScriptCompiler(files, references, "9.0"), ScriptRepairs.All, new FalseAlarmCheck(new InstructionCheck(Path.Combine(game.RepairFolder, "Game")), "Door.Differs", "Door.IsWide"));

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles).Because(result.Message);
			await Assert.That(result.Changes.Select(change => change.Repair)).IsEquivalentTo(["MissingMember"]);
			await Assert.That(result.Logic.Emptied).IsEqualTo(0);
			await Assert.That(result.DifferentMethods.Count).IsEqualTo(2).Because("the report still names them");
			await Assert.That(game.Read(ExportedGame.DoorFile)).IsEqualTo(before);
		}
	}

	/// <summary>
	/// The comparison can see a difference and still decide nothing, because a call in the method leads into code that it cannot follow. The
	/// cast that the decompiler lost comes back there too. If the answer stays the same afterwards, the method goes back to how it was and the
	/// message names it.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ADifferenceBehindACallThatNobodyCanFollowIsRepairedOrNamed(bool isSettled)
	{
		SmallGame small = await SmallGame.Export("""
			namespace Game
			{
				public class Door : UnityEngine.MonoBehaviour
				{
					public int n;
					public int Step(string text) { int more = int.Parse(text.Trim()); n = (byte)(n + 1); return more; }
					public int Count(int more) { return more + 7; }
				}
			}
			""");
		using ExportedGame game = await ExportedGame.Create(small);
		string before = game.Read(ExportedGame.DoorFile);
		await Assert.That(before).Contains("n++;").Because("the decompiler loses the cast, which is what this test is about");
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		string[] references = [Path.Combine(runtime, "System.Runtime.dll"), Path.Combine(runtime, "System.Private.CoreLib.dll"), typeof(UnityEngine.Object).Assembly.Location];
		UnfollowedCallCheck check = new(new InstructionCheck(Path.Combine(game.RepairFolder, "Game")), isSettled ? [] : ["Door.Step"]);

		ProjectRepairResult result = game.Repair((files, _) => new SdkScriptCompiler(files, references, "9.0"), ScriptRepairs.All, check);

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles).Because(result.Message);
			await Assert.That(result.Logic.Emptied).IsEqualTo(0);
			await Assert.That(result.DifferentMethods).IsEmpty();
			if (isSettled)
			{
				await Assert.That(result.Changes.Select(change => change.Repair)).IsEquivalentTo(["NarrowedNumber"]);
				await Assert.That(game.Read(ExportedGame.DoorFile)).Contains("n = (byte)(n + 1);").And.DoesNotContain("n++;");
				await Assert.That(result.Logic.RepairedSame).IsEqualTo(1);
				await Assert.That(result.Message).DoesNotContain("saw a difference");
			}
			else
			{
				await Assert.That(result.Changes).IsEmpty();
				await Assert.That(game.Read(ExportedGame.DoorFile)).IsEqualTo(before);
				await Assert.That(result.Message).Contains("Nothing was changed.").And.Contains("Attention: in 1 method the comparison saw a difference, but could not follow the code behind a call");
				await Assert.That(File.ReadAllText(Path.Combine(game.RepairFolder, "RepairReport.md"))).Contains("## Methods with a difference that nobody could follow").And.Contains("Door.Step");
			}
		}
	}

	/// <summary>
	/// A method and its lambda are repaired at one place. The cast that the decompiler lost makes the method right again. That must stay,
	/// although the comparison never decides about the lambda, and the message still names the lambda.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ARepairThatSettlesAMethodStaysAlthoughItsLambdaIsNeverSettled(bool decidesOthers)
	{
		SmallGame small = await SmallGame.Export("""
			namespace Game
			{
				public class Door : UnityEngine.MonoBehaviour
				{
					public int n;
					public System.Func<int> Make(string text) { n = (byte)(n + 1); return () => int.Parse(text.Trim()) + 1; }
				}
			}
			""");
		using ExportedGame game = await ExportedGame.Create(small);
		await Assert.That(game.Read(ExportedGame.DoorFile)).Contains("n++;").Because("the decompiler loses the cast, which is what this test is about");
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		string[] references = [Path.Combine(runtime, "System.Runtime.dll"), Path.Combine(runtime, "System.Private.CoreLib.dll"), typeof(UnityEngine.Object).Assembly.Location];
		UnfollowedCallCheck check = new(new InstructionCheck(Path.Combine(game.RepairFolder, "Game")), ["<>c__DisplayClass1_0.<Make>b__0"], decidesOthers);

		ProjectRepairResult result = game.Repair((files, _) => new SdkScriptCompiler(files, references, "9.0"), ScriptRepairs.All, check);

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles).Because(result.Message);
			await Assert.That(result.UndecidedMethods.Select(method => method.Method)).IsEquivalentTo(["<>c__DisplayClass1_0.<Make>b__0"]).Because("the lambda has this name, or the test checks nothing");
			await Assert.That(result.Changes.Select(change => change.Repair)).IsEquivalentTo(["NarrowedNumber"]);
			await Assert.That(game.Read(ExportedGame.DoorFile)).Contains("n = (byte)(n + 1);").And.DoesNotContain("n++;");
			await Assert.That(result.Logic.Emptied).IsEqualTo(0);
			await Assert.That(result.DifferentMethods).IsEmpty();
			await Assert.That(result.Message).Contains("Attention: in 1 method the comparison saw a difference, but could not follow the code behind a call");
		}
	}

	[Test]
	public async Task AMethodThatNothingElseHelpsIsEmptiedAndNamed()
	{
		using ExportedGame game = await ExportedGame.Create();
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		string[] references = [Path.Combine(runtime, "System.Runtime.dll"), Path.Combine(runtime, "System.Private.CoreLib.dll"), typeof(UnityEngine.Object).Assembly.Location];
		// C# 6 has no functions inside of methods.
		ProjectRepairResult result = game.Repair((files, _) => new SdkScriptCompiler(files, references, "6"), [FakeRepair.EmptyBody()], new InstructionCheck(Path.Combine(game.RepairFolder, "Game")));

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles).Because(string.Join('\n', result.Errors));
			await Assert.That((result.Changes.Single().Member, result.Changes.Single().Code)).IsEqualTo(("Depth(int)", "CS8059"));
			await Assert.That(result.Logic.Emptied).IsEqualTo(1);
			await Assert.That(result.Logic.UntouchedDifferent).IsEqualTo(0);
		}
	}
}
