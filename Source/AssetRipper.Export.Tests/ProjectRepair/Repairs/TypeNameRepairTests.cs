using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

namespace AssetRipper.Export.Tests.ProjectRepair.Repairs;

/// <summary>
/// Tests <see cref="TypeNameRepair"/>.
/// </summary>
internal class TypeNameRepairTests
{
	private const string Library = "namespace UnityEngine { public class Component { } }";

	[Test]
	public async Task ANameWithTwoMeaningsGetsAnAlias()
	{
		using RepairFixture game = RepairFixture.Create("""
			using Rewired.Internal;
			using UnityEngine;
			namespace Rewired.Internal { public class GUIText { public int Size; public static GUIText Create() { return new GUIText(); } } }
			public class Door : Component
			{
				public GUIText Label;
				public int Open(GUIText text) { Label = GUIText.Create(); return text.Size + Label.Size; }
			}
			""", Library, "namespace UnityEngine { public class Component { } public class GUIText { } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0104"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new TypeNameRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetRemovedLines("Door.cs")).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["using GUIText = Rewired.Internal.GUIText;"]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
			await Assert.That(changes.Count).IsEqualTo(1).Because("one alias is enough for all places");
			await Assert.That(changes[0].Effect).IsEqualTo(RepairEffect.SameCode);
			await Assert.That(changes[0].Members.Select(member => member.Name).Order(StringComparer.Ordinal)).IsEquivalentTo(["Label", "Open"]);
		}
	}

	[Test]
	public async Task AGenericTypeAndAnAttributeGetTheirFullNames()
	{
		using RepairFixture game = RepairFixture.Create("""
			using Rewired.Internal;
			using UnityEngine;
			namespace Rewired.Internal { public class Pool<T> { public T Value; } public class MarkAttribute : System.Attribute { } }
			[Mark]
			public class Door : Component
			{
				public Pool<int> First;
				public Pool<string> Second = new Pool<string>();
			}
			""", Library, "namespace UnityEngine { public class Component { } public class Pool<T> { } public class MarkAttribute : System.Attribute { } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0104"]);
		game.Repair(new TypeNameRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(
			[
				"[global::Rewired.Internal.MarkAttribute]",
				"public global::Rewired.Internal.Pool<int> First;",
				"public global::Rewired.Internal.Pool<string> Second = new global::Rewired.Internal.Pool<string>();",
			]);
			await Assert.That(game.GetRemovedLines("Door.cs").Count).IsEqualTo(3);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The script is inside of the namespace <c>UnityEngine</c>, so the type of the editor hides the one that the game means. C# only complains about
	/// the nested type at first, and all other uses become errors when that one is right.
	/// </summary>
	[Test]
	[Arguments("public int Send(int value) { Event found = Event.From(value); return found.GetHashCode(); }")]
	[Arguments("public int Send(int value) { Event.From(value); return value; }")]
	[Arguments("public int Send(int value) { return value; }")]
	public async Task ATypeThatTheEditorHidesIsWrittenOutEverywhere(string method)
	{
		const string Types = "namespace UnityEngine.InputForUI { public struct Event { public enum Type { None, Move } public static Event From(int value) { return default(Event); } } public interface IProvider { void Request(Event.Type type); int Count(); } }";
		using RepairFixture game = RepairFixture.Create($$"""
			using UnityEngine.InputForUI;
			namespace UnityEngine.InputSystem.Plugins { public class Provider : IProvider { private int count; public int Count() { return count; } {{method}} void IProvider.Request(Event.Type type) { if (type == Event.Type.Move) { count++; } } } }
			""", Types, $"{Types} namespace UnityEngine {{ public class Event {{ }} }}");

		await Assert.That(game.GetErrorCodes()).Contains("CS0426");
		game.Repair(new TypeNameRepair());

		using (Assert.Multiple())
		{
			await Assert.That(string.Join('\n', game.GetErrors())).IsEqualTo("");
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The same without a nested type, so the first message is already about the use of the wrong type.
	/// </summary>
	[Test]
	[Arguments("public int Send() { return Event.From(3); }", "CS0117")]
	[Arguments("public int Send(Event e) { return e.Size; }", "CS1061")]
	[Arguments("public bool Send() { return Maker.Make() == Event.None; }", "CS0117")]
	[Arguments("public void Send(out Event e) { e = Maker.Make(); }", "CS0029")]
	public async Task TheMessagesAboutAWrongTypeLeadToTheRightOne(string method, string code)
	{
		const string Types = "namespace UnityEngine.InputForUI { public class Event { public int Size; public static Event None; public static int From(int value) { return value; } } public static class Maker { public static Event Make() { return null; } } }";
		using RepairFixture game = RepairFixture.Create($$"""
			using UnityEngine.InputForUI;
			namespace UnityEngine.InputSystem { public class Provider { {{method}} } }
			""", Types, $"{Types} namespace UnityEngine {{ public class Event {{ }} }}");

		await Assert.That(game.GetErrorCodes()).Contains(code);
		game.Repair(new TypeNameRepair());

		using (Assert.Multiple())
		{
			await Assert.That(string.Join('\n', game.GetErrors())).IsEqualTo("");
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	public async Task ANamespaceWithTheNameOfATypeIsAvoided()
	{
		using RepairFixture game = RepairFixture.Create("""
			using Rewired;
			namespace Rewired { public class Lamp { public static int Count; } }
			namespace Game.Rooms { public class Door { public int Open() { return Lamp.Count; } } }
			""", Library, "namespace UnityEngine { public class Component { } } namespace Game.Lamp { public class Bulb { } }");

		await Assert.That(game.GetErrors()).IsNotEmpty();
		game.Repair(new TypeNameRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Game/Rooms/Door.cs")).IsEquivalentTo(["return global::Rewired.Lamp.Count;"]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The script is inside of the namespace <c>UnityEngine</c>, so C# finds the event of the editor there and never looks at the imports.
	/// </summary>
	[Test]
	public async Task ATypeOfANamespaceAroundTheScriptIsAvoided()
	{
		const string library = "namespace UnityEngine.InputForUI { public struct Event { public enum Type { None, Move } } public interface IProvider { void Request(Event.Type type); int Count(); } }";
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine.InputForUI;
			namespace UnityEngine.InputSystem.Plugins { public class Provider : IProvider { private int count; public int Count() { return count; } void IProvider.Request(Event.Type type) { if (type == Event.Type.Move) { count++; } } } }
			""", library, library + " namespace UnityEngine { public class Event { } }");

		await Assert.That(game.GetErrorCodes()).Contains("CS0426");
		game.Repair(new TypeNameRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The game has no <c>UnityEngine.Random</c>, because nothing uses it. In the project the name means that one, which is static.
	/// </summary>
	[Test]
	public async Task AStaticTypeDoesNotTakeThePlaceOfAnother()
	{
		using RepairFixture game = RepairFixture.Create("""
			using System;
			namespace UnityEngine.Shapes { public class Points { private static readonly Random Source = new Random(5); public static Random Get(Random other) { return other ?? Source; } } }
			""", Library, "namespace UnityEngine { public class Component { } public static class Random { } }");

		await Assert.That(game.GetErrorCodes()).Contains("CS0723");
		game.Repair(new TypeNameRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// An assembly with a definition cannot use <c>Assembly-CSharp</c>, so the full name would only give another error.
	/// </summary>
	[Test]
	public async Task ATypeOfAnAssemblyThatCannotBeSeenKeepsItsName()
	{
		using RepairFixture game = RepairFixture.Create("public class Door { public int Open() { return Net.Commands.Count; } }", extra: ("Commands", "namespace Net { public static class Commands { public static int Count; } }"));
		// The export also writes such an assembly into the definition, but Unity ignores it there.
		ScriptAssembly own = game.Context.Project.Assemblies[0] with { DefinitionFile = "Assets/Door.asmdef", References = ["Commands"] };
		game.Context.Project = game.Context.Project with { Assemblies = [own, new ScriptAssembly("Commands", null, [], [], [], true)] };
		string before = game.Read("Door.cs");

		await Assert.That(game.GetErrors()).IsNotEmpty();
		IReadOnlyList<RepairChange> changes = game.Repair(new AssemblyReferenceRepair(), new FrameworkLibraryRepair(), new TypeNameRepair());

		using (Assert.Multiple())
		{
			await Assert.That(changes.Count).IsEqualTo(1).Because("only the line with using goes");
			await Assert.That(game.Read("Door.cs")).IsEqualTo(before.Replace("using Net;\n\n", "", StringComparison.Ordinal).Replace("using Net;\r\n\r\n", "", StringComparison.Ordinal));
		}

		game.Context.Project = game.Context.Project with { Assemblies = [own, game.Context.Project.Assemblies[1] with { DefinitionFile = "Assets/Commands.asmdef" }] };
		game.Repair(new TypeNameRepair());

		await Assert.That(game.Read("Door.cs")).Contains("global::Net.Commands.Count").Because("it can be seen now");
	}

	/// <summary>
	/// A type without a namespace comes before all imported ones, so nothing is ambiguous for C#.
	/// </summary>
	[Test]
	public async Task ATypeWithoutANamespaceDoesNotTakeThePlaceOfAnother()
	{
		using RepairFixture game = RepairFixture.Create("""
			using Rewired;
			public class Door { public Controller Own; public void Set(Input input) { Own = input.First; } }
			""",
			"namespace Rewired { public class Controller { } public class Input { public Controller First; } }",
			"public class Controller { } namespace Rewired { public class Controller { } public class Input { public Controller First; } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0029"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new TypeNameRepair(), new TypeArgumentRepair(), new CastRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(changes.Count).IsEqualTo(1);
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["public global::Rewired.Controller Own;"]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	public async Task ATypeThatTheEditorDoesNotHaveKeepsItsNameAndTheImportGoes()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine.Old;
			public class Door { public int Open() { return Boundary.Size; } }
			""", "namespace UnityEngine.Old { public static class Boundary { public static int Size; } }", "namespace UnityEngine { public class Component { } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0234"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new TypeNameRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0103"]).Because("no name helps if there is no such type");
			await Assert.That(game.GetRemovedLines("Door.cs")).IsEquivalentTo(["using UnityEngine.Old;"]);
			await Assert.That(game.GetAddedLines("Door.cs")).IsEmpty();
			await Assert.That(changes.Count).IsEqualTo(1);
		}
	}
}
