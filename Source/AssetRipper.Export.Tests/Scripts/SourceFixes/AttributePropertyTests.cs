using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Export.Tests.Scripts.SourceFixes;

/// <summary>
/// Tests that a property which an attribute sets in its brackets can be read and written again (CS0617).
/// </summary>
internal class AttributePropertyTests
{
	private const string Scripts = "Assembly-CSharp";

	private const string Source = """
		using System;

		namespace Game
		{
			public class BaseAttribute : Attribute
			{
				public string Title { get; set; }
			}

			public class CommandAttribute : BaseAttribute
			{
				public int Order { get; set; }
				public string Unused { get; set; }
				private bool hidden;
				public bool Hidden { get { return hidden; } set { hidden = value; } }
				public int Twice { get { return Order; } set { Order = value * 2; } }
			}

			public class Console
			{
				[Command(Title = "open", Order = 3, Hidden = true, Twice = 4)]
				public void Open() { }
			}
		}
		""";

	[Test]
	public async Task MissingGettersComeBack()
	{
		FaultyGame game = await FaultyGame.Create(RemoveGetters, (Scripts, Source));

		ExportedGame before = await game.Export(typeof(AttributePropertyProcessor));
		ExportedGame after = await game.Export();

		string script = after.GetScript("CommandAttribute");
		using (Assert.Multiple())
		{
			await Assert.That(before.ErrorCodes).IsEquivalentTo(["CS0617"]);
			await Assert.That(after.Errors).IsEmpty();
			await Assert.That(after.GetScript("BaseAttribute")).Contains("public string Title { get; set; }").Because("the compiler made this property, and the decompiler knows it again");
			await Assert.That(script).Contains("public int Order { get; set; }").And.Contains("return hidden;");
			await Assert.That(script).DoesNotContain("Unused { get;").Because("no attribute sets it");
			await Assert.That(script).Contains("throw null;").Because("nobody knows what the getter of Twice returned");
		}
	}

	[Test]
	public async Task SetterOnlyComesBackIfItsFieldIsKnown()
	{
		FaultyGame game = await FaultyGame.Create(loaded =>
		{
			TypeDefinition command = loaded.GetType("Game.CommandAttribute");
			RemoveSetter(command, "Hidden");
			RemoveSetter(command, "Twice");
		}, (Scripts, Source));
		LoadedGame loaded = game.Load();

		new AttributePropertyProcessor(_ => new HashSet<string>([Scripts])).Process(loaded.Data);

		IList<PropertyDefinition> properties = loaded.GetType("Game.CommandAttribute").Properties;
		using (Assert.Multiple())
		{
			await Assert.That(properties.Single(p => p.Name == "Hidden").SetMethod!.CilMethodBody!.Instructions.Select(i => i.ToString()[9..]))
				.IsEquivalentTo(["ldarg.0", "ldarg.1", "stfld System.Boolean Game.CommandAttribute::hidden", "ret"]);
			await Assert.That(properties.Single(p => p.Name == "Twice").SetMethod).IsNull().Because("its getter does not say where the value goes");
		}
	}

	[Test]
	public async Task AttributesOfTheEngineAreLeftAlone()
	{
		FaultyGame game = await FaultyGame.Create(RemoveGetters, (Scripts, Source));
		LoadedGame loaded = game.Load();

		new AttributePropertyProcessor(_ => new HashSet<string>()).Process(loaded.Data);

		await Assert.That(loaded.GetType("Game.CommandAttribute").Properties.Where(p => p.GetMethod is not null)).IsEmpty();
	}

	private static void RemoveGetters(LoadedGame game)
	{
		foreach (TypeDefinition type in (TypeDefinition[])[game.GetType("Game.BaseAttribute"), game.GetType("Game.CommandAttribute")])
		{
			foreach (PropertyDefinition property in type.Properties)
			{
				type.Methods.Remove(property.GetMethod!);
				property.GetMethod = null;
			}
		}
		// The body used one of the removed methods.
		game.GetType("Game.CommandAttribute").Methods.Single(m => m.Name == "set_Twice").CilMethodBody = CreateEmptyBody();
	}

	private static void RemoveSetter(TypeDefinition type, string name)
	{
		PropertyDefinition property = type.Properties.Single(p => p.Name == name);
		type.Methods.Remove(property.SetMethod!);
		property.SetMethod = null;
	}

	private static CilMethodBody CreateEmptyBody()
	{
		CilMethodBody body = new();
		body.Instructions.Add(CilOpCodes.Ret);
		return body;
	}
}
