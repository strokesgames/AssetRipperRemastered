using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

namespace AssetRipper.Export.Tests.ProjectRepair.Repairs;

/// <summary>
/// Scripts that compile, but not to what the game does. No error leads to these places, only the comparison of the methods.
/// </summary>
internal class SilentChangeTests
{
	private const string Empty = "namespace UnityEngine { public class Component { } }";

	/// <summary>
	/// The library of the editor has an operator that the linker removed from the game, because the game only compares references.
	/// </summary>
	[Test]
	public async Task ReferencesAreComparedAsObjects()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door
			{
				public bool Has(Component c) { return c != null; }
				public bool IsSame(Component a, Component b) { return a == b; }
				public bool IsText(string a, string b) { return a == b; }
				public bool IsDoor(Door a, Door b) { return a != b; }
			}
			""", Empty, "namespace UnityEngine { public class Base { public static bool operator ==(Base a, Base b) { return true; } public static bool operator !=(Base a, Base b) { return false; } } public class Component : Base { } }");

		await Assert.That(game.GetErrors()).IsEmpty();
		await Assert.That(game.GetDifferentMethods().Count).IsEqualTo(2);
		game.Clarify("Door.cs", new ReferenceComparisonRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["return (object)c != null;", "return (object)a == (object)b;"]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The game only has the method for numbers with a fraction, and the arguments are whole numbers.
	/// </summary>
	[Test]
	public async Task ACallKeepsTheOverloadOfTheGame()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door
			{
				public int low;
				public int high;
				public float Pick() { return Dice.Range(low, high); }
				public float Exact(float a, float b) { return Dice.Range(a, b); }
			}
			""", "namespace UnityEngine { public class Dice { public static float Range(float a, float b) { return a + b; } } }",
			"namespace UnityEngine { public class Dice { public static float Range(float a, float b) { return a + b; } public static int Range(int a, int b) { return a - b; } } }");

		await Assert.That(game.GetErrors()).IsEmpty();
		await Assert.That(game.GetDifferentMethods().Single()).Contains("Door::Pick");
		IReadOnlyList<RepairChange> changes = game.Clarify("Door.cs", new ArgumentCastRepair());

		using (Assert.Multiple())
		{
			await Assert.That(changes.Count).IsEqualTo(1);
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["return Dice.Range((float)low, (float)high);"]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The decompiler makes a short form out of these and loses the cast, so the numbers would grow forever.
	/// </summary>
	[Test]
	[Arguments("public int n; public void Step() { n = (byte)(n + 1); }", "n = (byte)(n + 1);")]
	[Arguments("public int n; public void Step() { n = (short)(n * 3); }", "n = (short)(n * 3);")]
	[Arguments("public uint n; public void Step() { n = (byte)(n >> 8); }", "n = (byte)(n >> 8);")]
	[Arguments("public static int n; public void Step() { n = (ushort)(n - 1); }", "n = (ushort)(n - 1);")]
	public async Task ANumberThatTheGameCutsIsCut(string code, string expected)
	{
		using RepairFixture game = RepairFixture.Create($"public class Door {{ {code} }}");

		await Assert.That(game.GetDifferentMethods().Single()).Contains("Door::Step").Because(game.Read("Door.cs"));
		game.Clarify("Door.cs", new NarrowedNumberRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo([expected]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	[Arguments("public int n; public void Step() { n += 3; n++; }")]
	[Arguments("public int n; public void Step() { n = (byte)(n + 1); n += 3; }")]
	[Arguments("public int n; public Door Next() { return this; } public void Step() { Next().n++; }")]
	public async Task ANumberThatTheGameDoesNotAlwaysCutIsLeftAlone(string code)
	{
		using RepairFixture game = RepairFixture.Create($"public class Door {{ {code} }}");

		await Assert.That(game.Clarify("Door.cs", new NarrowedNumberRepair())).IsEmpty();
	}

	/// <summary>
	/// If the editor has the same methods as the game, a cast changes nothing.
	/// </summary>
	[Test]
	public async Task ACallWithoutAnotherOverloadIsLeftAlone()
	{
		using RepairFixture game = RepairFixture.Create("using UnityEngine; public class Door { public int low; public float Pick() { return Dice.Range(low); } }",
			"namespace UnityEngine { public class Dice { public static float Range(float a) { return a; } } }");

		await Assert.That(game.Clarify("Door.cs", new ArgumentCastRepair())).IsEmpty();
	}
}
