using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.Tests.ProjectRepair.Repairs;

/// <summary>
/// Tests the repairs that take something away: <see cref="EmptyBodyRepair"/>, <see cref="PartRepair"/> and <see cref="MemberRepair"/>.
/// </summary>
internal class HarmfulRepairTests
{
	private const string Library = "namespace UnityEngine { public class Marker : System.Attribute { public Marker(int size) { } } public static class Old { public static int Size; } }";
	private const string EditorLibrary = "namespace UnityEngine { public class Marker : System.Attribute { public Marker() { } } public static class Old { } }";
	private const string Error = "CS0117";

	private static readonly IScriptRepair[] Harm = [new EmptyBodyRepair(), new PartRepair(), new MemberRepair()];

	[Test]
	public async Task OneBodyIsReplacedByAStubWithItsCodeInComments()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door { public int Open(int angle) { if (angle > 2) { return Old.Size; } return angle; } public int Close() { return 2; } }
			""", Library, EditorLibrary);

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo([Error]);
		IReadOnlyList<RepairChange> changes = game.Repair(Harm);

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(changes.Single().Effect).IsEqualTo(RepairEffect.EmptiesBody);
			await Assert.That(changes.Single().Members.Single().Name).IsEqualTo("Open");
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(
			[
				"// The project does not compile with this body: CS0117: 'Old' does not contain a definition for 'Size'",
				"// The recovered code:",
				"// {",
				"// \tif (angle > 2)",
				"// \t{",
				"// \t\treturn Old.Size;",
				"// \t}",
				"// \treturn angle;",
				"// }",
				"return default;",
			]);
			await Assert.That(game.GetDifferentMethods().Single()).Contains("Door::Open");
		}
	}

	[Test]
	public async Task StubsAreSafeToCall()
	{
		using RepairFixture game = RepairFixture.Create("""
			using System.Collections;
			using System.Threading.Tasks;
			using UnityEngine;
			public class Door
			{
				private int size;
				public IEnumerator Routine() { yield return Old.Size; }
				public Task Work() { return Task.FromResult(Old.Size); }
				public Task<int> Count() { return Task.FromResult(Old.Size); }
				public void Fill(out int a, out string b) { a = Old.Size; b = ""; }
				public ref int Get() { size = Old.Size; return ref size; }
				public int Short => Old.Size;
				public int Both { get { return Old.Size; } set { size = Old.Size; } }
				public static int operator +(Door a, int b) { return Old.Size; }
				public int this[int index] => Old.Size + index;
			}
			public struct Place { public int X; public int Y; public Place(int x) { X = Old.Size; Y = x; } }
			""", Library, EditorLibrary);

		IReadOnlyList<RepairChange> changes = game.Repair(Harm);
		string door = game.Read("Door.cs");

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty().Because(door);
			await Assert.That(changes.Select(change => change.Effect).Distinct()).IsEquivalentTo([RepairEffect.EmptiesBody]);
			await Assert.That(changes.Count).IsEqualTo(11);
			await Assert.That(changes.SelectMany(change => change.Members).Select(member => member.Name)).Contains("get_Short");
			await Assert.That(door).Contains("yield break;");
			await Assert.That(door).Contains("return global::System.Threading.Tasks.Task.CompletedTask;");
			await Assert.That(door).Contains("return global::System.Threading.Tasks.Task.FromResult<int>(default(int));");
			await Assert.That(door).Contains("a = default;");
			await Assert.That(door).Contains("b = default;");
			await Assert.That(door).Contains("throw null;");
			await Assert.That(door).Contains("public int Short");
			await Assert.That(game.Read("Place.cs")).Contains("this = default;");
		}
	}

	/// <summary>
	/// For C#, five characters end a line, and a name in a game can have some of them.
	/// </summary>
	[Test]
	public async Task EveryLineEndOfCSharpBeginsANewComment()
	{
		const string text = "a\rb\nc\r\nd\u0085e\u2028f\u2029g\n\nh";

		string[] lines = [.. SourceComment.Create(text).Select(comment => comment.Content)];
		CompilerMessage message = new(null, 0, 0, "CS0103", $"The name 'x\u2028}} evil();' does not exist {new string('a', 299)}\ud83d\ude00{new string('b', 50)}");
		IReadOnlyList<Comment> comments = SourceComment.Create("Reason", message, "Code", text);

		using (Assert.Multiple())
		{
			await Assert.That(lines).IsEquivalentTo([" a", " b", " c", " d", " e", " f", " g", "", " h"]);
			await Assert.That(comments.All(comment => comment.Content.IndexOfAny(['\r', '\n', '\u0085', '\u2028', '\u2029']) < 0)).IsTrue();
			await Assert.That(comments[1].Content).IsEqualTo($" }} evil();' does not exist {new string('a', 300 - "The name 'x\u2028} evil();' does not exist ".Length)}...");
		}
	}

	[Test]
	public async Task AnAttributeAndAFirstValueBecomeComments()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			[Marker(3)]
			public class Door
			{
				[Marker(4)] public int First;
				public int Second = Old.Size;
				public static int Third = Old.Size;
				public int Fourth = 4;
				public int Turn([Marker(5)] int angle) { return angle; }
			}
			""", Library, EditorLibrary);

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS1729"]);
		IReadOnlyList<RepairChange> changes = game.Repair(Harm);
		RepairChange second = changes.Single(change => change.Members[0].Name == "Second");
		RepairChange third = changes.Single(change => change.Members[0].Name == "Third");

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(changes.Count).IsEqualTo(5);
			await Assert.That(changes.Select(change => change.Effect).Distinct()).IsEquivalentTo([RepairEffect.RemovesPart]).Because("the method with an attribute at its parameter keeps its body");
			await Assert.That(game.Read("Door.cs")).Contains("return angle;");
			await Assert.That(second.Members.Select(member => member.Name)).IsEquivalentTo(["Second", ".ctor"]);
			await Assert.That(third.Members.Select(member => member.Name)).IsEquivalentTo(["Third", ".cctor"]);
			await Assert.That(game.GetAddedLines("Door.cs")).Contains("// [Marker(3)]");
			await Assert.That(game.GetAddedLines("Door.cs")).Contains("// Second = Old.Size");
			await Assert.That(game.GetAddedLines("Door.cs")).Contains("public static int Third;");
			await Assert.That(game.Read("Door.cs")).Contains("public int Fourth = 4;");
		}
	}

	[Test]
	public async Task AnAttributeThatDecidesWhatIsSavedStays()
	{
		using RepairFixture game = RepairFixture.Create("public class Door { [UnityEngine.SerializeField] private int size; [UnityEngine.Other] private int other; public int Get() { return size + other; } }",
			"namespace UnityEngine { public class SerializeField : System.Attribute { } public class Other : System.Attribute { } }", "namespace UnityEngine { public class Component { } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0246"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new PartRepair());

		using (Assert.Multiple())
		{
			await Assert.That(changes.Count).IsEqualTo(1);
			await Assert.That(game.Read("Door.cs")).Contains("[SerializeField]");
			await Assert.That(game.Read("Door.cs")).Contains("// [Other]");
		}
	}

	[Test]
	public async Task OnlyAMemberThatNothingNeedsBecomesAComment()
	{
		const string types = "namespace UnityEngine { public class Old { } public class Device { } }";
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door
			{
				public Old Saved;
				public Old Used;
				public Old Free;
				public int Good;
				public void Click(Old old) { }
				public void Hidden(Old old) { }
				public Old Last { get; set; }
			}
			public class Single { public Old Only; }
			""", types, "namespace UnityEngine { public class Device { } }");
		game.Context.Saved.Add("Door.Saved");
		game.Context.Used.Add("Door.Used");
		game.Context.CalledByAssets.Add("Door.Click");
		game.Context.Used.Add("Door.set_Last");

		IReadOnlyList<RepairChange> changes = game.Repair(Harm);
		string door = game.Read("Door.cs");

		using (Assert.Multiple())
		{
			await Assert.That(changes.Select(change => change.Members[0].Name).Order(StringComparer.Ordinal)).IsEquivalentTo(["Free", "Hidden", "Only"]);
			await Assert.That(changes.Select(change => change.Effect).Distinct()).IsEquivalentTo([RepairEffect.RemovesMember]);
			await Assert.That(door).Contains("\tpublic Old Saved;");
			await Assert.That(door).Contains("\tpublic Old Used;");
			await Assert.That(door).Contains("\tpublic void Click(Old old)");
			await Assert.That(door).Contains("\tpublic Old Last");
			await Assert.That(door).Contains("// public Old Free;");
			await Assert.That(door).Contains("// public void Hidden(Old old)");
			await Assert.That(game.Read("Single.cs")).Contains("// public Old Only;").Because("a comment needs no other member");
			await Assert.That(game.GetErrors().Count).IsEqualTo(4);
		}
	}

	/// <summary>
	/// Without the override the scripts compile, and the method of the base type runs instead.
	/// </summary>
	[Test]
	public async Task AMemberThatIsCalledThroughItsBaseTypeKeepsItsDeclaration()
	{
		const string types = "namespace UnityEngine { public class Old { } public class Device { } }";
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public abstract class Platform { public virtual int Start(Old old) { return 1; } }
			public interface IPlatform { int Stop(Old old); int Size(Old old); }
			public class Steam : Platform, IPlatform
			{
				public override int Start(Old old) { return 2; }
				public int Stop(Old old) { return 3; }
				int IPlatform.Size(Old old) { return 4; }
				public int Free(Old old) { return 5; }
			}
			""", types, "namespace UnityEngine { public class Device { } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0246"]);
		IReadOnlyList<RepairChange> changes = game.Repair(Harm);
		string steam = game.Read("Steam.cs");

		using (Assert.Multiple())
		{
			await Assert.That(changes.SelectMany(change => change.Members).Where(member => member.DeclaringType!.Name == "Steam").Select(member => member.Name)).IsEquivalentTo(["Free"]);
			await Assert.That(steam).Contains("\tpublic override int Start(Old old)");
			await Assert.That(steam).Contains("\tpublic int Stop(Old old)");
			await Assert.That(steam).Contains("\tint IPlatform.Size(Old old)");
			await Assert.That(steam).Contains("// public int Free(Old old)");
		}
	}

	[Test]
	public async Task CommentsOfAMemberStayWhenTheNextOneGoes()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door { public int Good; public Old First; public Old Second; public Old Third; }
			""", "namespace UnityEngine { public class Old { } }", "namespace UnityEngine { public class Component { } }");

		game.Repair(Harm);
		string[] lines = [.. game.Read("Door.cs").Split('\n').Select(line => line.Trim())];

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrorCodes()).IsEmpty().Because(game.Read("Door.cs"));
			await Assert.That(lines.Where(line => line.StartsWith("// public Old", StringComparison.Ordinal))).IsEquivalentTo(["// public Old First;", "// public Old Second;", "// public Old Third;"]);
		}
	}
}
