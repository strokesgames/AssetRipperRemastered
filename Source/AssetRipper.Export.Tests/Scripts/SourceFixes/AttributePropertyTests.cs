using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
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

	/// <summary>
	/// Nearly every attribute has a property without a setter, like Name here. Looking for attributes that set one must not change
	/// how a game is written that needs nothing.
	/// </summary>
	[Test]
	public async Task AMonoGameThatNeedsNoFixIsWrittenWithTheSameBytes()
	{
		FaultyGame game = await FaultyGame.Create(ScriptingBackend.Mono, _ => { }, (Scripts, QuietSource));
		LoadedGame untouched = game.Load();
		LoadedGame processed = game.Load();
		// Every processor looks up base types, and that alone is not what this is about.
		LookUpBaseTypes(untouched);
		LookUpBaseTypes(processed);

		new AttributePropertyProcessor(_ => new HashSet<string>([Scripts])).Process(processed.Data);

		Dictionary<string, string> expected = Write(untouched);
		Dictionary<string, string> written = Write(processed);
		using (Assert.Multiple())
		{
			await Assert.That(written[Scripts]).IsEqualTo(expected[Scripts]);
			await Assert.That(written["UnityEngine"]).IsEqualTo(expected["UnityEngine"]);
			await Assert.That(processed.GetType("Game.LabelAttribute").Properties.Single(p => p.Name == "Name").SetMethod).IsNull();
		}
	}

	/// <summary>
	/// The files of a real game have the names that were loaded. Here only the loaded assembly has the new name, so this shows that the
	/// files are asked before anything else is read: they have no attribute that sets a property with this name.
	/// </summary>
	[Test]
	public async Task AMonoGameIsAskedThroughItsFilesFirst()
	{
		FaultyGame game = await FaultyGame.Create(ScriptingBackend.Mono, RenameOrderInMemory, (Scripts, Source));
		LoadedGame loaded = game.Load();

		new AttributePropertyProcessor(_ => new HashSet<string>([Scripts])).Process(loaded.Data);

		await Assert.That(GetProperty(loaded, "Game.CommandAttribute", "Rank").GetMethod).IsNull();
	}

	[Test]
	public async Task AMonoGameGetsItsGettersBack()
	{
		FaultyGame game = await FaultyGame.Create(ScriptingBackend.Mono, RemoveGetters, (Scripts, Source));
		LoadedGame loaded = game.Load();

		new AttributePropertyProcessor(_ => new HashSet<string>([Scripts])).Process(loaded.Data);

		using (Assert.Multiple())
		{
			await Assert.That(GetProperty(loaded, "Game.BaseAttribute", "Title").GetMethod).IsNotNull().Because("Command sets the property of its base type");
			await Assert.That(GetProperty(loaded, "Game.CommandAttribute", "Order").GetMethod).IsNotNull();
			await Assert.That(GetProperty(loaded, "Game.CommandAttribute", "Unused").GetMethod).IsNull().Because("no attribute sets it");
		}
	}

	/// <summary>
	/// Project Repair was tested with assemblies that were read completely, so with the repair on nothing is asked first.
	/// </summary>
	[Test]
	public async Task AMonoGameIsReadCompletelyIfThatIsAskedFor()
	{
		FaultyGame game = await FaultyGame.Create(ScriptingBackend.Mono, RenameOrderInMemory, (Scripts, Source));
		LoadedGame loaded = game.Load();

		new AttributePropertyProcessor(_ => new HashSet<string>([Scripts]), readEverything: true).Process(loaded.Data);

		await Assert.That(GetProperty(loaded, "Game.CommandAttribute", "Rank").GetMethod?.Name?.Value).IsEqualTo("get_Rank");
	}

	/// <summary>
	/// The assemblies of an IL2CPP game are made in memory and have no file whose names could be trusted, so everything is read as before.
	/// </summary>
	[Test]
	public async Task AnIl2CppGameIsSearchedThroughItsAttributesAndNotItsFiles()
	{
		FaultyGame game = await FaultyGame.Create(ScriptingBackend.IL2Cpp, RenameOrderInMemory, (Scripts, Source));
		LoadedGame loaded = game.Load();

		new AttributePropertyProcessor(_ => new HashSet<string>([Scripts])).Process(loaded.Data);

		await Assert.That(GetProperty(loaded, "Game.CommandAttribute", "Rank").GetMethod?.Name?.Value).IsEqualTo("get_Rank");
	}

	private const string QuietSource = """
		using System;

		namespace Game
		{
			public class LabelAttribute : Attribute
			{
				public LabelAttribute(string name) { Name = name; }
				public string Name { get; }
				public int Order { get; set; }
			}

			public enum Kind { Small, Big }

			[Label("door", Order = 2)]
			public class Door
			{
				[Label("Name")] public Kind Kind = Kind.Big;
				[Obsolete("closed", false)]
				public string Describe(int count)
				{
					string text = "";
					for (int i = 0; i < count; i++)
					{
						text += Kind.ToString() + i;
					}
					return text;
				}
			}
		}
		""";

	private static void RenameOrderInMemory(LoadedGame game)
	{
		// Only this property loses its getter, so that no other name leads to the attribute.
		TypeDefinition command = game.GetType("Game.CommandAttribute");
		PropertyDefinition order = GetProperty(game, "Game.CommandAttribute", "Order");
		command.Methods.Remove(order.GetMethod!);
		order.GetMethod = null;
		command.Methods.Single(m => m.Name == "get_Twice").CilMethodBody = CreateEmptyBody();
		order.Name = "Rank";
		CustomAttribute attribute = game.GetType("Game.Console").Methods.Single(m => m.Name == "Open").CustomAttributes.Single();
		attribute.Signature!.NamedArguments.Single(a => a.MemberName == "Order").MemberName = "Rank";
	}

	private static void LookUpBaseTypes(LoadedGame game)
	{
		RuntimeContext? context = game.Data.AssemblyManager.RuntimeContext;
		foreach (TypeDefinition type in game.Modules.Values.SelectMany(module => module.GetAllTypes()))
		{
			for (TypeDefinition? current = type; current?.BaseType is { } baseType;)
			{
				current = baseType.TryResolve(context, out TypeDefinition? definition) ? definition : null;
			}
		}
	}

	private static PropertyDefinition GetProperty(LoadedGame game, string type, string name)
	{
		return game.GetType(type).Properties.Single(p => p.Name == name);
	}

	/// <summary>
	/// Writes every assembly like an export does. The text stands for the bytes.
	/// </summary>
	private static Dictionary<string, string> Write(LoadedGame game)
	{
		IAssemblyManager manager = game.Data.AssemblyManager;
		Dictionary<string, string> result = new(StringComparer.Ordinal);
		foreach (AssemblyDefinition assembly in manager.GetAssemblies())
		{
			Stream stream = manager.GetStreamForAssembly(assembly);
			stream.Position = 0;
			using MemoryStream copy = new();
			stream.CopyTo(copy);
			result[assembly.Name!.Value] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(copy.ToArray()));
		}
		return result;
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
