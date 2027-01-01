using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Export.Tests.Scripts.SourceFixes;

/// <summary>
/// Tests that a nested type is as visible as the members that show it (CS0050 to CS0061).
/// </summary>
internal class NestedTypeAccessTests
{
	private const string Library = "Game.Library";
	private const string Scripts = "Assembly-CSharp";

	private const string Source = """
		using System.Collections.Generic;

		namespace Game
		{
			public class Door
			{
				public enum State { Open, Closed }
				public class Part { public class Screw { } }
				public struct Lock { public State Kind; }
				public class Key { }
				public class Handle : Key { }
				public class Bell { }
				public class Frame { }
				private Bell bell;
				protected Handle handle;
				internal IDictionary<int, State[]> states;
				public IList<Part.Screw> GetScrews() { return null; }
				public void Set(ref Lock value) { }
				public Frame GetFrame() { return null; }
				public bool Ring() { return bell == null; }
			}

			internal class Window
			{
				internal enum Color { Red, Green }
				public Color GetColor() { return Color.Red; }
			}
		}
		""";

	[Test]
	public async Task NestedTypesBecomeAsVisibleAsTheMembers()
	{
		FaultyGame game = await FaultyGame.Create(HideTypes, (Scripts, Source));

		ExportedGame before = await game.Export(typeof(NestedTypeAccessProcessor));
		ExportedGame after = await game.Export();

		string script = after.GetScript("Door");
		using (Assert.Multiple())
		{
			await Assert.That(before.ErrorCodes).Contains("CS0050").And.Contains("CS0051").And.Contains("CS0052").Because(string.Join('\n', before.Errors));
			await Assert.That(after.Errors).IsEmpty();
			await Assert.That(script).Contains("public class Part").And.Contains("public class Screw").And.Contains("public struct Lock");
			await Assert.That(script).Contains("public enum State").Because("the visible structure shows it");
			await Assert.That(script).Contains("protected class Handle : Key").And.Contains("protected class Key").Because("only derived classes see the field");
			await Assert.That(script).Contains("private class Bell").Because("only a private field shows it");
		}
	}

	/// <summary>
	/// A type that becomes visible shows other types, which have to become visible too, and so on.
	/// </summary>
	[Test]
	public async Task AChainOfHiddenTypesIsFollowedToItsEnd()
	{
		const string Chain = "namespace Game { public class Door { public class First { public Second Next; } public class Second { public Third Next; } public class Third { public Fourth Next; } public class Fourth { } public First GetFirst() { return null; } } }";
		FaultyGame game = await FaultyGame.Create(loaded =>
		{
			// In this order, one look at every type is not enough.
			foreach (TypeDefinition type in loaded.GetType("Game.Door").NestedTypes)
			{
				type.Attributes = (type.Attributes & ~TypeAttributes.VisibilityMask) | TypeAttributes.NestedPrivate;
			}
		}, (Scripts, Chain));

		await Assert.That((await game.Export()).Errors).IsEmpty();
	}

	[Test]
	public async Task TypesInsideOfAHiddenTypeStayAsTheyAre()
	{
		FaultyGame game = await FaultyGame.Create(_ => { }, (Scripts, Source));

		ExportedGame before = await game.Export(typeof(NestedTypeAccessProcessor));
		ExportedGame after = await game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(before.Errors).IsEmpty();
			await Assert.That(after.GetScript("Window")).Contains("internal enum Color").Because("nobody outside of the assembly sees the public method");
			await Assert.That(after.AllText).IsEqualTo(before.AllText);
		}
	}

	[Test]
	[Arguments(ScriptExportMode.Decompiled, TypeAttributes.NestedPublic)]
	[Arguments(ScriptExportMode.Hybrid, TypeAttributes.NestedPrivate)]
	[Arguments(ScriptExportMode.DllExportWithoutRenaming, TypeAttributes.NestedPrivate)]
	public async Task OnlyAssembliesThatBecomeSourceAreChanged(ScriptExportMode mode, TypeAttributes expected)
	{
		FaultyGame game = await FaultyGame.Create(HideTypes, (Library, Source));
		LoadedGame loaded = game.Load();
		loaded.Settings.ExportSettings.ScriptExportMode = mode;

		new ExportHandler(loaded.Settings).Process(loaded.Data);

		await Assert.That(loaded.GetType("Game.Door").NestedTypes.Single(t => t.Name == "Part").Attributes & TypeAttributes.VisibilityMask).IsEqualTo(expected);
	}

	private static void HideTypes(LoadedGame game)
	{
		foreach (TypeDefinition type in game.GetType("Game.Door").NestedTypes.SelectMany(t => t.NestedTypes.Prepend(t)))
		{
			type.Attributes = (type.Attributes & ~TypeAttributes.VisibilityMask) | TypeAttributes.NestedPrivate;
		}
	}
}
