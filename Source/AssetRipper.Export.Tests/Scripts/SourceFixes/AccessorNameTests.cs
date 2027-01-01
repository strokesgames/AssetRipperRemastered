using AsmResolver.DotNet;
using AssetRipper.Assets.Generics;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Endian;
using AssetRipper.Processing;
using AssetRipper.Processing.Assemblies;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Extensions;
using System.Text;

namespace AssetRipper.Export.Tests.Scripts.SourceFixes;

/// <summary>
/// Tests that properties and events whose names an obfuscator changed fit to their accessors again (CS0115, CS0534, CS0535).
/// </summary>
internal class AccessorNameTests
{
	private const string Library = "Game.Library";
	private const string Scripts = "Assembly-CSharp";

	private const string LibrarySource = """
		using System;

		namespace Game
		{
			public interface IDoor
			{
				int Width { get; set; }
				string this[int index] { get; }
				event Action Opened;
			}

			public abstract class Door
			{
				public abstract int Height { get; }
				public string Label { get; protected set; }
			}
		}
		""";

	private const string ScriptSource = """
		using System;
		using System.Collections;

		namespace Game
		{
			public class WoodenDoor : Door, IDoor
			{
				public int Width { get; set; }
				public override int Height { get { return 3; } }
				public string this[int index] { get { return index.ToString(); } }
				public event Action Opened;

				public int Measure(IDoor other)
				{
					other.Width = 5;
					Label = other[2];
					if (Opened != null)
					{
						Opened();
					}
					return other.Width + Height + Width;
				}
			}

			public class Steps : IEnumerator
			{
				public object Current { get { return null; } }
				public bool MoveNext() { return false; }
				public void Reset() { }
			}
		}
		""";

	[Test]
	public async Task PropertiesAndEventsGetTheNameOfTheirAccessors()
	{
		FaultyGame game = await FaultyGame.Create(Obfuscate, (Library, LibrarySource), (Scripts, ScriptSource));

		ExportedGame before = await game.Export(typeof(AccessorNameProcessor));
		ExportedGame after = await game.Export();

		string script = after.GetScript("WoodenDoor");
		using (Assert.Multiple())
		{
			await Assert.That(before.ErrorCodes).Contains("CS0534").And.Contains("CS0535").Because("the names of the interface and of the base class are other ones");
			await Assert.That(after.Errors).IsEmpty();
			await Assert.That(script).Contains("public int KKKK").And.Contains("public override int MMMM").And.Contains("event Action NNNN;");
			await Assert.That(script).Contains("other.KKKK = 5").And.Contains("return other.KKKK + MMMM + KKKK;");
			await Assert.That(after.GetScript("Steps")).Contains("public object Current").Because("this is the name in the class library");
		}
	}

	[Test]
	public async Task AnAccessorWithItsUsualNameHasTheOriginalOne()
	{
		FaultyGame game = await FaultyGame.Create(loaded =>
		{
			loaded.RenameMethods("set_Width", "LLLL");
			RenameProperties(loaded, "Width");
		}, (Library, LibrarySource), (Scripts, ScriptSource));

		ExportedGame after = await game.Export();

		using (Assert.Multiple())
		{
			await Assert.That((await game.Export(typeof(AccessorNameProcessor))).ErrorCodes).Contains("CS0535");
			await Assert.That(after.Errors).IsEmpty();
			await Assert.That(after.GetScript("IDoor")).Contains("int Width { get; set; }");
		}
	}

	/// <summary>
	/// An attribute has the name of the property as a text in its data, so nothing else points from there to the property.
	/// </summary>
	[Test]
	public async Task TheBracketsOfAnAttributeGetTheNewNameToo()
	{
		const string Source = """
			namespace Game
			{
				public interface IOrdered { int Order { get; set; } }
				public class CommandAttribute : System.Attribute, IOrdered { public int Order { get; set; } }
				public class Console { [Command(Order = 3)] public void Open() { } }
			}
			""";
		FaultyGame game = await FaultyGame.Create(loaded =>
		{
			loaded.RenameMethods("get_Order", "KKKK");
			loaded.RenameMethods("set_Order", "LLLL");
			RenameProperties(loaded, "Order");
			CustomAttribute attribute = loaded.GetType("Game.Console").Methods.Single(method => method.Name == "Open").CustomAttributes.Single();
			attribute.Signature!.NamedArguments[0].MemberName = loaded.GetType("Game.CommandAttribute").Properties.Single().Name;
		}, (Scripts, Source));

		ExportedGame after = await game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(after.Errors).IsEmpty();
			await Assert.That(after.GetScript("Console")).Contains("[Command(KKKK = 3)]");
		}
	}

	[Test]
	public async Task PropertiesWithTheSameNameKeepItAndTheAccessorsFollow()
	{
		FaultyGame game = await FaultyGame.Create(loaded =>
		{
			loaded.RenameMethods("get_Width", "KKKK");
			loaded.RenameMethods("set_Width", "LLLL");
		}, (Library, LibrarySource), (Scripts, ScriptSource));
		LoadedGame loaded = game.Load();

		new AccessorNameProcessor(_ => new HashSet<string>([Library, Scripts])).Process(loaded.Data);

		using (Assert.Multiple())
		{
			foreach (string type in (string[])["Game.IDoor", "Game.WoodenDoor"])
			{
				await Assert.That(loaded.GetType(type).Properties.Select(p => p.Name!.Value)).Contains("Width").And.DoesNotContain("KKKK");
				await Assert.That(loaded.GetType(type).Methods.Select(m => m.Name!.Value)).Contains("get_Width").And.Contains("set_Width").And.DoesNotContain("KKKK");
			}
			await Assert.That(FindUnresolved(loaded)).IsEmpty();
			await Assert.That((await game.Export()).Errors).IsEmpty();
		}
	}

	[Test]
	[Arguments("\u03A3\u03C5", "\u03A3\u03C5")]
	[Arguments("\u03A3\u03A2", "KKKK")]
	public async Task OnlyANameThatCSharpCanWriteIsKept(string property, string expected)
	{
		// No letter has the number 03A2.
		FaultyGame game = await FaultyGame.Create(loaded =>
		{
			loaded.RenameMethods("get_Count", "KKKK");
			loaded.GetType("Game.Box").Properties.Single().Name = property;
		}, (Scripts, "namespace Game { public class Box { public int Count { get { return 3; } } } }"));
		LoadedGame loaded = game.Load();

		new AccessorNameProcessor(_ => new HashSet<string>([Scripts])).Process(loaded.Data);

		TypeDefinition box = loaded.GetType("Game.Box");
		using (Assert.Multiple())
		{
			await Assert.That(box.Properties.Single().Name!.Value).IsEqualTo(expected);
			await Assert.That(box.Methods.Select(m => m.Name!.Value)).Contains($"get_{expected}");
		}
	}

	[Test]
	public async Task TheCodeStaysTheSame()
	{
		FaultyGame game = await FaultyGame.Create(Obfuscate, (Library, LibrarySource), (Scripts, ScriptSource));
		LoadedGame loaded = game.Load();
		string before = GetCode(loaded);

		new AccessorNameProcessor(_ => new HashSet<string>([Library, Scripts])).Process(loaded.Data);

		using (Assert.Multiple())
		{
			await Assert.That(GetCode(loaded)).IsEqualTo(before);
			await Assert.That(loaded.GetType("Game.WoodenDoor").Methods.Select(m => m.Name!.Value)).Contains("get_KKKK").And.Contains("set_KKKK").And.DoesNotContain("KKKK");
			await Assert.That(FindUnresolved(loaded)).IsEmpty();
		}
	}

	[Test]
	public async Task GameWithTheUsualNamesIsNotChanged()
	{
		FaultyGame game = await FaultyGame.Create(_ => { }, (Library, LibrarySource), (Scripts, ScriptSource));

		ExportedGame before = await game.Export(typeof(AccessorNameProcessor));
		ExportedGame after = await game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(before.Errors).IsEmpty();
			await Assert.That(after.AllText).IsEqualTo(before.AllText);
		}
	}

	[Test]
	[Arguments("the code loads the name as text", true, false)]
	[Arguments("a component has the name as text", false, true)]
	public async Task NameThatIsAlsoATextStays(string reason, bool isInCode, bool isInAsset)
	{
		string call = isInCode ? """public string GetName() { return "LLLL"; }""" : "";
		FaultyGame game = await FaultyGame.Create(loaded =>
		{
			Obfuscate(loaded);
			if (isInAsset)
			{
				IMonoBehaviour behaviour = loaded.Collection.CreateMonoBehaviour();
				byte[] length = loaded.Collection.EndianType is EndianType.LittleEndian ? [4, 0, 0, 0] : [0, 0, 0, 4];
				byte[] data = [1, 1, 1, 1, .. length, .. Encoding.UTF8.GetBytes("LLLL"), 7, 7, 7, 7];
				behaviour.Structure = new UnloadedStructure(behaviour, loaded.Data.AssemblyManager, new ReadOnlyArraySegment<byte>(data), false);
			}
		}, (Library, LibrarySource), (Scripts, ScriptSource + $$"""namespace Game { public class Caller { {{call}} } }"""));
		LoadedGame loaded = game.Load();

		new AccessorNameProcessor(_ => new HashSet<string>([Library, Scripts])).Process(loaded.Data);

		IEnumerable<string> names = loaded.GetType("Game.WoodenDoor").Methods.Select(m => m.Name!.Value);
		using (Assert.Multiple())
		{
			await Assert.That(names).Contains("KKKK").And.Contains("LLLL").Because(reason);
			await Assert.That(names).Contains("get_MMMM").Because("no text has this one");
		}
	}

	[Test]
	public async Task PropertyKeepsItsNameIfUnitySavesItsField()
	{
		FaultyGame game = await FaultyGame.Create(loaded => RenameProperties(loaded, "Speed", "Weight"), (Scripts, """
			using UnityEngine;

			namespace Game
			{
				public class Car : MonoBehaviour
				{
					[field: SerializeField]
					public int Speed { get; private set; }
					public int Weight { get; private set; }
				}
			}
			"""));
		LoadedGame loaded = game.Load();

		new AccessorNameProcessor(_ => new HashSet<string>([Scripts])).Process(loaded.Data);

		TypeDefinition car = loaded.GetType("Game.Car");
		using (Assert.Multiple())
		{
			await Assert.That(car.Fields.Select(f => f.Name!.Value)).IsEquivalentTo(["<PCarSpeed>k__BackingField", "<Weight>k__BackingField"]);
			await Assert.That(car.Properties.Select(p => p.Name!.Value)).IsEquivalentTo(["PCarSpeed", "Weight"]);
		}
	}

	[Test]
	public async Task NewNameNeverMeetsAnotherMember()
	{
		FaultyGame game = await FaultyGame.Create(loaded =>
		{
			loaded.RenameMethods("get_Count", "get_Open");
			RenameProperties(loaded, "Count");
		}, (Scripts, """
			namespace Game
			{
				public class Box
				{
					public int Count { get { return Open(2); } }
					public int Open(int times) { return times; }
				}
			}
			"""));

		ExportedGame after = await game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(after.Errors).IsEmpty();
			await Assert.That(after.GetScript("Box")).Contains("Open_2").And.Contains("Open(2)");
		}
	}

	/// <summary>
	/// Gives every property and event a name of its own, and equal methods equal names.
	/// </summary>
	private static void Obfuscate(LoadedGame game)
	{
		game.RenameMethods("get_Width", "KKKK");
		game.RenameMethods("set_Width", "LLLL");
		game.RenameMethods("get_Height", "MMMM");
		game.RenameMethods("add_Opened", "NNNN");
		game.RenameMethods("remove_Opened", "OOOO");
		game.RenameMethods("get_Label", "PPPP");
		RenameProperties(game, "Width", "Height", "Label", "Item", "Current");
		foreach (TypeDefinition type in game.Modules.Values.SelectMany(m => m.GetAllTypes()))
		{
			foreach (EventDefinition @event in type.Events)
			{
				string name = $"E{type.Name}";
				if (type.Fields.FirstOrDefault(f => f.Name == @event.Name) is { } field)
				{
					field.Name = name;
				}
				@event.Name = name;
			}
		}
	}

	private static void RenameProperties(LoadedGame game, params string[] names)
	{
		foreach (TypeDefinition type in game.Modules.Values.SelectMany(m => m.GetAllTypes()))
		{
			foreach (PropertyDefinition property in type.Properties.Where(p => names.Contains(p.Name!.Value)))
			{
				string name = $"P{type.Name}{property.Name}";
				if (type.Fields.FirstOrDefault(f => f.Name == $"<{property.Name}>k__BackingField") is { } field)
				{
					field.Name = $"<{name}>k__BackingField";
				}
				property.Name = name;
			}
		}
	}

	/// <summary>
	/// The operations of all methods. The position of a method identifies it, because its name can change.
	/// </summary>
	private static string GetCode(LoadedGame game)
	{
		return string.Join('\n', game.Modules.Values
			.SelectMany(m => m.GetAllTypes())
			.SelectMany(t => t.Methods.Select((m, i) => $"{t.FullName} {i}: {string.Join(' ', m.CilMethodBody?.Instructions.Select(x => x.OpCode.ToString()) ?? [])}")));
	}

	private static List<string> FindUnresolved(LoadedGame game)
	{
		return [.. game.Modules.Values
			.SelectMany(m => m.GetImportedMemberReferences())
			.Where(r => r.DeclaringType?.Namespace == "Game" && !r.TryResolve(game.Data.AssemblyManager.RuntimeContext, out _))
			.Select(r => r.FullName)];
	}
}
