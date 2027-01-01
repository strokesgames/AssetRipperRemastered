using AssetRipper.Assets;
using AssetRipper.Assets.Generics;
using AssetRipper.Assets.Metadata;
using AssetRipper.Assets.Traversal;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.GUI.Web.SceneViewer;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_108;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.UnityTexEnv;
using System.Text;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.SceneViewer.Details;

/// <summary>
/// How every kind of field reaches the browser.
/// </summary>
internal class FieldValueTests
{
	public static IEnumerable<Func<(Action<AssetWalker> Visit, string Expected)>> GetValues()
	{
		yield return () => (walker => walker.VisitPrimitive(true), "true");
		yield return () => (walker => walker.VisitPrimitive(false), "false");
		yield return () => (walker => walker.VisitPrimitive((sbyte)-5), "-5");
		yield return () => (walker => walker.VisitPrimitive((byte)200), "200");
		yield return () => (walker => walker.VisitPrimitive((short)-300), "-300");
		yield return () => (walker => walker.VisitPrimitive((ushort)60000), "60000");
		yield return () => (walker => walker.VisitPrimitive(int.MinValue), "-2147483648");
		yield return () => (walker => walker.VisitPrimitive(uint.MaxValue), "4294967295");
		// JavaScript would make 9007199254740992 of the first one.
		yield return () => (walker => walker.VisitPrimitive(9007199254740993), "\"9007199254740993\"");
		yield return () => (walker => walker.VisitPrimitive(7L), "\"7\"");
		yield return () => (walker => walker.VisitPrimitive(ulong.MaxValue), "\"18446744073709551615\"");
		yield return () => (walker => walker.VisitPrimitive(4.5f), "4.5");
		yield return () => (walker => walker.VisitPrimitive(0.1f), "0.1");
		yield return () => (walker => walker.VisitPrimitive(0.1), "0.1");
		yield return () => (walker => walker.VisitPrimitive(float.NaN), "\"NaN\"");
		yield return () => (walker => walker.VisitPrimitive(float.PositiveInfinity), "\"Infinity\"");
		yield return () => (walker => walker.VisitPrimitive(double.NegativeInfinity), "\"-Infinity\"");
		yield return () => (walker => walker.VisitPrimitive('x'), "\"x\"");
		yield return () => (walker => walker.VisitPrimitive('\ud800'), "\"\\uFFFD\"");
		yield return () => (walker => walker.VisitPrimitive("a\n\"b\""), "\"a\\n\\u0022b\\u0022\"");
		yield return () => (walker => walker.VisitPrimitive((Utf8String)"text"), "\"text\"");
		yield return () => (walker => walker.VisitPrimitive(new byte[2048]), "\"2048 bytes\"");
		yield return () => (walker => walker.EnterList(new byte[3]), "\"3 bytes\"");
	}

	[Test]
	[MethodDataSource(nameof(GetValues))]
	public async Task ValueIsWhatTheBrowserCanHold(Action<AssetWalker> visit, string expected)
	{
		FieldValues values = await ReadAsync(new(), visit);

		await Assert.That(ToText(values)).IsEqualTo($"[{{\"n\":\"field\",\"v\":{expected}}}]");
	}

	/// <summary>
	/// A Unity project has more fields than a game. An export fills them with something, but nobody can learn anything from that here.
	/// </summary>
	[Test]
	public async Task OnlyTheFieldsOfTheGameAreThere()
	{
		ViewerTestGame game = new();
		ITransform door = game.AddToScene("Door");
		IMeshRenderer renderer = ViewerTestGame.AddComponent(door, ClassIDType.MeshRenderer, game.SceneAssets.CreateMeshRenderer());
		AssetLinks links = new(await game.Viewer.GetSceneAsync(game.Scene));

		string place = ToText(FieldValueWalker.Read(door, game.SceneAssets, links));
		string look = ToText(FieldValueWalker.Read(renderer, game.SceneAssets, links));

		using (Assert.Multiple())
		{
			await Assert.That(place).Contains("m_LocalRotation").And.DoesNotContain("m_LocalEulerAnglesHint");
			await Assert.That(look).Contains("m_LightmapIndex").And.DoesNotContain("m_StitchLightmapSeams");
		}
	}

	[Test]
	public async Task LongListKeepsItsLengthAndItsFirstEntries()
	{
		FieldValues values = await ReadAsync(new(), walker => VisitList(walker, 300, i => walker.VisitPrimitive(i)));

		using JsonDocument json = JsonDocument.Parse(values.Json);
		JsonElement field = json.RootElement[0];
		JsonElement entries = field.GetProperty("c");
		using (Assert.Multiple())
		{
			await Assert.That(field.GetProperty("l").GetInt32()).IsEqualTo(300);
			await Assert.That(entries.GetArrayLength()).IsEqualTo(100);
			await Assert.That(entries[99].GetRawText()).IsEqualTo("{\"n\":\"99\",\"v\":99}");
			await Assert.That(values.IsCut).IsFalse().Because("the length says that there are more");
		}
	}

	[Test]
	public async Task EmptyListAndListOfListsAreValid()
	{
		FieldValues empty = await ReadAsync(new(), walker => VisitList(walker, 0, _ => { }));
		FieldValues nested = await ReadAsync(new(), walker => VisitList(walker, 2, _ => VisitList(walker, 1, walker.VisitPrimitive)));

		using (Assert.Multiple())
		{
			await Assert.That(ToText(empty)).IsEqualTo("[{\"n\":\"field\",\"l\":0,\"c\":[]}]");
			await Assert.That(ToText(nested)).IsEqualTo("[{\"n\":\"field\",\"l\":2,\"c\":[{\"n\":\"0\",\"l\":1,\"c\":[{\"n\":\"0\",\"v\":0}]},{\"n\":\"1\",\"l\":1,\"c\":[{\"n\":\"0\",\"v\":0}]}]}]");
		}
	}

	[Test]
	[Arguments(4000, 1)]
	[Arguments(40, 100)]
	public async Task TooManyFieldsAreCut(int fields, int entries)
	{
		ViewerTestGame game = new();
		WalkedAsset asset = new(walker =>
		{
			for (int i = 0; i < fields; i++)
			{
				VisitField(walker, $"field{i}", () => VisitList(walker, entries, _ => VisitStructure(walker, "x", () => walker.VisitPrimitive(1))));
			}
		});

		FieldValues values = FieldValueWalker.Read(asset, game.Assets, new AssetLinks(await game.Viewer.GetSceneAsync(game.Scene)));

		using JsonDocument json = JsonDocument.Parse(values.Json);
		using (Assert.Multiple())
		{
			await Assert.That(values.IsCut).IsTrue();
			await Assert.That(Count(json.RootElement)).IsEqualTo(3000);
		}

		static int Count(JsonElement fields) => fields.EnumerateArray().Sum(field => 1 + (field.TryGetProperty("c", out JsonElement children) ? Count(children) : 0));
	}

	[Test]
	public async Task LongTextIsCutBetweenCharacters()
	{
		string text = $"{new string('a', 9999)}\U0001F600{new string('b', 10000)}";

		FieldValues values = await ReadAsync(new(), walker => walker.VisitPrimitive((Utf8String)text));

		using JsonDocument json = JsonDocument.Parse(values.Json);
		using (Assert.Multiple())
		{
			await Assert.That(json.RootElement[0].GetProperty("v").GetString()).IsEqualTo(new string('a', 9999));
			await Assert.That(values.IsCut).IsTrue();
		}
	}

	/// <summary>
	/// The names of the properties of a material are the keys of a dictionary, and a link can be in the value.
	/// </summary>
	[Test]
	public async Task DictionaryWithTextKeysHasThemAsNames()
	{
		ViewerTestGame game = new();
		ITexture2D texture = game.Assets.CreateTexture2D();
		texture.Name = "Brick";
		IMaterial material = game.Assets.CreateMaterial();
		for (int i = 0; i < 150; i++)
		{
			AddTexture(material, $"_Texture{i}", i == 1 ? texture : null);
		}

		FieldValues values = FieldValueWalker.Read(material, material.Collection, new AssetLinks(await game.Viewer.GetSceneAsync(game.Scene)));

		using JsonDocument json = JsonDocument.Parse(values.Json);
		JsonElement textures = Find(Find(json.RootElement, "m_SavedProperties").GetProperty("c"), "m_TexEnvs");
		JsonElement second = textures.GetProperty("c")[1];
		using (Assert.Multiple())
		{
			await Assert.That(textures.GetProperty("l").GetInt32()).IsEqualTo(150);
			await Assert.That(textures.GetProperty("c").GetArrayLength()).IsEqualTo(100);
			await Assert.That(second.GetProperty("n").GetString()).IsEqualTo("_Texture1");
			await Assert.That(Find(second.GetProperty("c"), "m_Texture").GetProperty("a").GetProperty("name").GetString()).IsEqualTo("Brick");
			await Assert.That(Find(second.GetProperty("c"), "m_Scale").GetProperty("c").GetArrayLength()).IsEqualTo(2);
		}
	}

	[Test]
	public async Task OtherDictionariesAndPairsHaveKeyAndValue()
	{
		KeyValuePair<int, bool> pair = new(5, true);
		KeyValuePair<int, bool>[] pairs = [pair];

		FieldValues dictionary = await ReadAsync(new(), walker =>
		{
			walker.EnterDictionary(pairs);
			walker.EnterDictionaryPair(pair);
			walker.VisitPrimitive(pair.Key);
			walker.DivideDictionaryPair(pair);
			walker.VisitPrimitive(pair.Value);
			walker.ExitDictionaryPair(pair);
			walker.ExitDictionary(pairs);
		});

		await Assert.That(ToText(dictionary)).IsEqualTo("[{\"n\":\"field\",\"l\":1,\"c\":[{\"n\":\"0\",\"c\":[{\"n\":\"key\",\"v\":5},{\"n\":\"value\",\"v\":true}]}]}]");
	}

	/// <summary>
	/// The dictionaries of scripts divide their pairs in another way than the ones of Unity's own classes.
	/// </summary>
	[Test]
	public async Task DictionaryOfAScriptHasItsKeysAsNames()
	{
		KeyValuePair<string, int> pair = new("speed", 3);
		KeyValuePair<string, int>[] pairs = [pair, pair];

		FieldValues dictionary = await ReadAsync(new(), walker =>
		{
			walker.EnterDictionary(pairs);
			for (int i = 0; i < pairs.Length; i++)
			{
				if (i > 0)
				{
					walker.DivideDictionary(pairs);
				}
				walker.EnterDictionaryPair(pair);
				walker.VisitPrimitive(pair.Key);
				walker.DividePair(pair);
				walker.VisitPrimitive(pair.Value);
				walker.ExitDictionaryPair(pair);
			}
			walker.ExitDictionary(pairs);
		});

		await Assert.That(ToText(dictionary)).IsEqualTo("[{\"n\":\"field\",\"l\":2,\"c\":[{\"n\":\"speed\",\"v\":3},{\"n\":\"speed\",\"v\":3}]}]");
	}

	[Test]
	public async Task PointerIsALinkAndSaysWhenItsTargetIsInTheScene()
	{
		ViewerTestGame game = new();
		game.AddToScene("House");
		ITransform door = game.AddToScene("Door");
		ITransform chair = game.AddPrefab("Chair");

		JsonElement inScene = await ReadPointerAsync(game, game.Assets.ForceCreatePPtr<IUnityObjectBase>(door.GameObject_C4P));
		JsonElement component = await ReadPointerAsync(game, game.Assets.ForceCreatePPtr<IUnityObjectBase>(door));
		JsonElement outside = await ReadPointerAsync(game, game.Assets.ForceCreatePPtr<IUnityObjectBase>(chair));

		using (Assert.Multiple())
		{
			await Assert.That(Describe(inScene)).IsEqualTo("Door, GameObject, 1");
			await Assert.That(Describe(component)).IsEqualTo("Door, Transform, 1").Because("a component has no name of its own");
			await Assert.That(Describe(outside)).IsEqualTo("Chair, Transform, -");
			await Assert.That(inScene.GetProperty("a").GetProperty("url").GetString()).IsEqualTo(new AssetLinks(await game.Viewer.GetSceneAsync(game.Scene)).GetUrl(door.GameObject_C4P!));
		}

		static string Describe(JsonElement field)
		{
			JsonElement link = field.GetProperty("a");
			return $"{link.GetProperty("name").GetString()}, {link.GetProperty("class").GetString()}, {(link.TryGetProperty("object", out JsonElement index) ? index.GetInt32() : "-")}";
		}
	}

	[Test]
	public async Task PointerWithoutATargetSaysWhy()
	{
		ViewerTestGame game = new();
		UnreadableObject unreadable = game.Assets.CreateAsset((int)ClassIDType.Light, static info => new UnreadableObject(info, [1, 2]));

		JsonElement empty = await ReadPointerAsync(game, default);
		JsonElement missing = await ReadPointerAsync(game, new PPtr<IUnityObjectBase>(7, 1234));
		JsonElement damaged = await ReadPointerAsync(game, game.Assets.ForceCreatePPtr<IUnityObjectBase>(unreadable));

		using (Assert.Multiple())
		{
			await Assert.That(empty.GetRawText()).IsEqualTo("{\"n\":\"field\",\"a\":null}");
			await Assert.That(missing.GetRawText()).IsEqualTo("{\"n\":\"field\",\"v\":\"Not in the loaded files (file 7, asset 1234)\"}");
			await Assert.That(damaged.GetProperty("a").GetProperty("class").GetString()).IsEqualTo("Light");
		}
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task SwitchOfTheComponentIsFound(bool isEnabled)
	{
		ViewerTestGame game = new();
		ILight light = game.Assets.CreateLight();
		light.Enabled = isEnabled ? (byte)1 : (byte)0;
		AssetLinks links = new(await game.Viewer.GetSceneAsync(game.Scene));

		using (Assert.Multiple())
		{
			await Assert.That(FieldValueWalker.Read(light, light.Collection, links).IsEnabled).IsEqualTo(isEnabled);
			await Assert.That(FieldValueWalker.Read(game.AddPrefab("Chair"), game.Assets, links).IsEnabled).IsNull().Because("a Transform cannot be switched off");
		}
	}

	/// <summary>
	/// The page shows a rotation in degrees when it finds these four in this order.
	/// </summary>
	[Test]
	public async Task FieldsHaveTheNamesAndTheOrderOfAUnityProject()
	{
		ViewerTestGame game = new();
		ITransform chair = game.AddPrefab("Chair");

		FieldValues values = FieldValueWalker.Read(chair, chair.Collection, new AssetLinks(await game.Viewer.GetSceneAsync(game.Scene)));

		using JsonDocument json = JsonDocument.Parse(values.Json);
		using (Assert.Multiple())
		{
			await Assert.That(GetNames("m_LocalRotation")).IsEqualTo("x y z w");
			await Assert.That(GetNames("m_LocalPosition")).IsEqualTo("x y z");
		}

		string GetNames(string field) => string.Join(' ', Find(json.RootElement, field).GetProperty("c").EnumerateArray().Select(child => child.GetProperty("n").GetString()));
	}

	private static void AddTexture(IMaterial material, string name, ITexture2D? texture)
	{
		AssetPair<Utf8String, UnityTexEnv_5> pair = material.SavedProperties_C21.TexEnvs_AssetDictionary_Utf8String_UnityTexEnv_5!.AddNew();
		pair.Key = name;
		pair.Value.Texture.SetAsset(material.Collection, texture);
	}

	private static async Task<FieldValues> ReadAsync(ViewerTestGame game, Action<AssetWalker> visit)
	{
		WalkedAsset asset = new(walker => VisitField(walker, "field", () => visit(walker)));
		return FieldValueWalker.Read(asset, game.Assets, new AssetLinks(await game.Viewer.GetSceneAsync(game.Scene)));
	}

	private static async Task<JsonElement> ReadPointerAsync(ViewerTestGame game, PPtr<IUnityObjectBase> pointer)
	{
		FieldValues values = await ReadAsync(game, walker => walker.VisitPPtr(pointer));
		using JsonDocument json = JsonDocument.Parse(values.Json);
		return json.RootElement[0].Clone();
	}

	private static string ToText(FieldValues values)
	{
		return Encoding.UTF8.GetString(values.Json.Span);
	}

	private static JsonElement Find(JsonElement fields, string name)
	{
		return fields.EnumerateArray().Single(field => field.GetProperty("n").GetString() == name);
	}

	private static void VisitField(AssetWalker walker, string name, Action visit)
	{
		IUnityAssetBase owner = EmptyAsset.Instance;
		if (walker.EnterField(owner, name))
		{
			visit();
			walker.ExitField(owner, name);
		}
	}

	private static void VisitStructure(AssetWalker walker, string field, Action visit)
	{
		IUnityAssetBase owner = EmptyAsset.Instance;
		if (walker.EnterAsset(owner))
		{
			VisitField(walker, field, visit);
			walker.ExitAsset(owner);
		}
	}

	private static void VisitList(AssetWalker walker, int length, Action<int> visit)
	{
		int[] list = [.. Enumerable.Range(0, length)];
		if (walker.EnterList(list))
		{
			for (int i = 0; i < length; i++)
			{
				if (i > 0)
				{
					walker.DivideList(list);
				}
				visit(i);
			}
			walker.ExitList(list);
		}
	}

	/// <summary>
	/// An asset with fields that no class of Unity has.
	/// </summary>
	private sealed class WalkedAsset(Action<AssetWalker> visitFields) : UnityAssetBase
	{
		public override void WalkStandard(AssetWalker walker)
		{
			if (walker.EnterAsset(this))
			{
				visitFields(walker);
				walker.ExitAsset(this);
			}
		}
	}
}
