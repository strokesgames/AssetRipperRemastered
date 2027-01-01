using AssetRipper.Assets.Generics;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Endian;
using AssetRipper.Primitives;
using AssetRipper.Processing.Assemblies;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Extensions;
using System.Text;

namespace AssetRipper.Export.Tests.Scripts.SourceFixes;

/// <summary>
/// Tests that a method keeps its name if the code or the assets of the game also have the name as text.
/// </summary>
internal class KeptNamesTests
{
	private const string Scripts = "Assembly-CSharp";
	private const string Name = "OpenDoor";

	private static Dictionary<string, Action<LoadedGame>> Assets { get; } = new()
	{
		["component that nobody read yet"] = AddUnreadComponent,
		["component that was read"] = AddReadComponent,
		["animation event"] = game => game.Collection.CreateAnimationClip().Events_C74.AddNew().FunctionName = Name,
	};

	[Test]
	[Arguments("", false)]
	[Arguments("public void Call(Player player) { player.Say(\"OpenDoor\"); }", true)]
	[Arguments("public const string Command = \"OpenDoor\";", true)]
	[Arguments("[Label(\"OpenDoor\")] public int Width;", true)]
	[Arguments("[Label(Texts = new object[] { \"Close\", \"OpenDoor\" })] public int Width;", true)]
	[Arguments("public void Call(Player player) { player.Say(\"Please OpenDoor now\"); }", false)]
	public async Task TextInTheCode(string member, bool isKept)
	{
		FaultyGame game = await CreateGame(_ => { }, member);

		await Assert.That(CountMethods(game)).IsEqualTo(isKept ? 2 : 1);
	}

	[Test]
	[Arguments("component that nobody read yet")]
	[Arguments("component that was read")]
	[Arguments("animation event")]
	public async Task TextInAnAsset(string asset)
	{
		FaultyGame game = await CreateGame(Assets[asset], "");

		await Assert.That(CountMethods(game)).IsEqualTo(2);
	}

	private static Task<FaultyGame> CreateGame(Action<LoadedGame> addAsset, string member)
	{
		return FaultyGame.Create(game =>
		{
			game.RenameMethods("OpenFirst", Name);
			game.RenameMethods("OpenSecond", Name);
			addAsset.Invoke(game);
		}, (Scripts, $$"""
			using System;

			namespace Game
			{
				public class LabelAttribute : Attribute
				{
					public LabelAttribute(string text = "") { }
					public object[] Texts { get; set; }
				}

				public class Player
				{
					public int OpenFirst() { return 1; }
					public bool OpenSecond() { return true; }
					public void Say(string text) { }
					{{member}}
				}
			}
			"""));
	}

	/// <summary>
	/// The number of methods that still have the name after the names of equal methods were changed.
	/// </summary>
	private static int CountMethods(FaultyGame game)
	{
		LoadedGame loaded = game.Load();
		new SameSignatureProcessor(_ => new HashSet<string>([Scripts])).Process(loaded.Data);
		return loaded.GetType("Game.Player").Methods.Count(m => m.Name == Name);
	}

	private static void AddUnreadComponent(LoadedGame game)
	{
		IMonoBehaviour behaviour = game.Collection.CreateMonoBehaviour();
		byte[] length = game.Collection.EndianType is EndianType.LittleEndian ? [8, 0, 0, 0] : [0, 0, 0, 8];
		byte[] data = [1, 1, 1, 1, .. length, .. Encoding.UTF8.GetBytes(Name), 7, 7, 7, 7];
		behaviour.Structure = new UnloadedStructure(behaviour, game.Data.AssemblyManager, new ReadOnlyArraySegment<byte>(data), false);
	}

	private static void AddReadComponent(LoadedGame game)
	{
		SerializableStructure call = (SerializableStructure)new CallType().CreateInstance(1, game.Collection.Version);
		call["method"].AsString = (Utf8String)Name;
		SerializableStructure structure = (SerializableStructure)new ComponentType().CreateInstance(0, game.Collection.Version);
		structure["calls"].AsAssetArray = [call];
		game.Collection.CreateMonoBehaviour().Structure = structure;
	}

	private sealed class ComponentType : SerializableType
	{
		public ComponentType() : base("Example", PrimitiveType.Complex, "Component")
		{
			Fields = [new(new CallType(), 1, "calls", false)];
			MaxDepth = 2;
		}
	}

	private sealed class CallType : SerializableType
	{
		public CallType() : base("Example", PrimitiveType.Complex, "Call")
		{
			Fields = [new(new TextType(), 0, "method", true)];
			MaxDepth = 1;
		}
	}

	private sealed class TextType : SerializableType
	{
		public TextType() : base(null, PrimitiveType.String, "string")
		{
			MaxDepth = 0;
		}
	}
}
