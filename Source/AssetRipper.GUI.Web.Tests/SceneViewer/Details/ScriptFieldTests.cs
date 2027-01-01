using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.SceneViewer.Details;

/// <summary>
/// The fields of scripts, which are only read when somebody asks for them.
/// </summary>
internal class ScriptFieldTests
{
	[Test]
	public async Task FieldsOfAScriptHaveTheirNamesAndValues()
	{
		ViewerTestGame game = new();
		BaseManager manager = ScriptTestGame.CreateManager();
		ITransform house = game.AddToScene("House");
		ITransform door = game.AddToScene("Door", house);
		IMonoScript script = ScriptTestGame.AddScript(game, "Shops", "HatShop");
		ScriptTestGame.AddBehaviour(house, script, manager, ScriptTestGame.CreateHatShopData(house, 4.5f, long.MaxValue, "Hats", door, 7, 8));

		JsonElement component = await ReadScriptAsync(game, manager);

		using (Assert.Multiple())
		{
			await Assert.That(component.GetProperty("class").GetString()).IsEqualTo("HatShop");
			await Assert.That(component.GetProperty("problem").GetString()).IsNull();
			await Assert.That(component.GetProperty("on").GetBoolean()).IsTrue();
			await Assert.That(component.GetProperty("cut").GetBoolean()).IsFalse();
			JsonElement[] fields = [.. component.GetProperty("fields").EnumerateArray()];
			await Assert.That(string.Join(", ", fields.Select(field => field.GetProperty("n").GetString()))).IsEqualTo("price, id, title, door, items");
			await Assert.That(fields[0].GetRawText()).IsEqualTo("{\"n\":\"price\",\"v\":4.5}");
			await Assert.That(fields[1].GetRawText()).IsEqualTo("{\"n\":\"id\",\"v\":\"9223372036854775807\"}");
			await Assert.That(fields[2].GetRawText()).IsEqualTo("{\"n\":\"title\",\"v\":\"Hats\"}");
			await Assert.That(fields[3].GetProperty("a").GetProperty("object").GetInt32()).IsEqualTo(1);
			await Assert.That(fields[4].GetRawText()).IsEqualTo("{\"n\":\"items\",\"l\":2,\"c\":[{\"n\":\"0\",\"v\":7},{\"n\":\"1\",\"v\":8}]}");
		}
	}

	/// <summary>
	/// The first one who reads the fields in the usual way puts them into the game. An export that looks at the same moment would see
	/// something else than without the viewer.
	/// </summary>
	[Test]
	public async Task LookingAtAScriptDoesNotChangeTheGame()
	{
		ViewerTestGame game = new();
		BaseManager manager = ScriptTestGame.CreateManager();
		ITransform house = game.AddToScene("House");
		IMonoBehaviour good = ScriptTestGame.AddBehaviour(house, ScriptTestGame.AddScript(game, "Shops", "HatShop"), manager, ScriptTestGame.CreateHatShopData(house, 1, 2, "", null));
		IMonoBehaviour damaged = ScriptTestGame.AddBehaviour(house, ScriptTestGame.AddScript(game, "Shops", "HatShop"), manager, [1, 2, 3]);
		object?[] before = [good.Structure, damaged.Structure];

		await ReadScriptAsync(game, manager);

		using (Assert.Multiple())
		{
			await Assert.That(good.Structure).IsTypeOf<UnloadedStructure>();
			await Assert.That(ReferenceEquals(good.Structure, before[0])).IsTrue();
			await Assert.That(ReferenceEquals(damaged.Structure, before[1])).IsTrue().Because("an export would still say what is wrong with it");
		}
	}

	[Test]
	[Arguments("no script", "The script of this component is not in the loaded files.")]
	[Arguments("no class", "The class Shops.BookShop is not in Assembly-CSharp.")]
	[Arguments("no assembly", "The class Shops.HatShop is not in Missing.")]
	[Arguments("damaged", "The data of this component does not fit to the fields of the class Shops.HatShop.")]
	[Arguments("not loaded", "The scripts of this game are not loaded, so nobody knows the names of the fields.")]
	public async Task ScriptThatCannotBeReadSaysWhy(string flaw, string expected)
	{
		ViewerTestGame game = new();
		BaseManager manager = ScriptTestGame.CreateManager(flaw is "not loaded" ? ScriptingBackend.Unknown : ScriptingBackend.Mono);
		ITransform house = game.AddToScene("House");
		IMonoScript? script = flaw switch
		{
			"no script" => null,
			"no class" => ScriptTestGame.AddScript(game, "Shops", "BookShop"),
			"no assembly" => ScriptTestGame.AddScript(game, "Shops", "HatShop", "Missing"),
			_ => ScriptTestGame.AddScript(game, "Shops", "HatShop"),
		};
		byte[] data = flaw is "damaged" ? [1, 2, 3, 4] : ScriptTestGame.CreateHatShopData(house, 1, 2, "", null);
		IMonoBehaviour behaviour = ScriptTestGame.AddBehaviour(house, script, manager, data);

		JsonElement component = await ReadScriptAsync(game, manager);
		// This is what an export leaves behind when it cannot read the fields either.
		behaviour.Structure = null;
		JsonElement afterExport = await ReadScriptAsync(game, manager);

		using (Assert.Multiple())
		{
			await Assert.That(component.GetProperty("problem").GetString()).IsEqualTo(expected);
			await Assert.That(component.GetProperty("fields").GetArrayLength()).IsEqualTo(0);
			await Assert.That(component.GetProperty("class").GetString()).IsEqualTo(script is null ? "MonoBehaviour" : script.ClassName_R.String);
			await Assert.That(component.TryGetProperty("script", out _)).IsEqualTo(script is not null);
			await Assert.That(afterExport.GetProperty("problem").GetString()).IsEqualTo(expected);
		}
	}

	[Test]
	public async Task FieldsThatWereReadBeforeAreShown()
	{
		ViewerTestGame game = new();
		BaseManager manager = ScriptTestGame.CreateManager();
		ITransform house = game.AddToScene("House");
		IMonoBehaviour behaviour = ScriptTestGame.AddBehaviour(house, ScriptTestGame.AddScript(game, "Shops", "HatShop"), manager, ScriptTestGame.CreateHatShopData(house, 9, 2, "", null));
		behaviour.Enabled = 0;
		SerializableStructure loaded = ((UnloadedStructure)behaviour.Structure!).LoadStructure()!;

		JsonElement component = await ReadScriptAsync(game, manager);

		using (Assert.Multiple())
		{
			await Assert.That(component.GetProperty("fields")[0].GetRawText()).IsEqualTo("{\"n\":\"price\",\"v\":9}");
			await Assert.That(component.GetProperty("on").GetBoolean()).IsFalse();
			await Assert.That(ReferenceEquals(behaviour.Structure, loaded)).IsTrue();
		}
	}

	[Test]
	public async Task HostileNameOfAScriptIsOnlyText()
	{
		const string Name = "\"},<script>x</script>";
		ViewerTestGame game = new();
		BaseManager manager = ScriptTestGame.CreateManager();
		ITransform house = game.AddToScene("House");
		ScriptTestGame.AddBehaviour(house, ScriptTestGame.AddScript(game, Name, Name), manager, []);

		JsonElement component = await ReadScriptAsync(game, manager);

		JsonElement script = component.GetProperty("script");
		using (Assert.Multiple())
		{
			await Assert.That(component.GetProperty("class").GetString()).IsEqualTo(Name);
			await Assert.That(script.GetProperty("name").GetString()).IsEqualTo(Name);
			await Assert.That(script.GetProperty("namespace").GetString()).IsEqualTo(Name);
			await Assert.That(script.GetProperty("assembly").GetString()).IsEqualTo("Assembly-CSharp");
			await Assert.That(script.GetProperty("code").GetString()).StartsWith("/SceneViewer/Script.cs?Path=").And.DoesNotContain("<");
			await Assert.That(component.GetRawText()).DoesNotContain("<script");
		}
	}

	/// <summary>
	/// Reads the first component after the Transform of the first object.
	/// </summary>
	private static async Task<JsonElement> ReadScriptAsync(ViewerTestGame game, IAssemblyManager manager)
	{
		ViewerScene scene = await game.Viewer.GetSceneAsync(game.Scene);
		return (await ObjectDetailsTests.ReadAsync(game, scene, 0, manager)).GetProperty("components")[1];
	}
}
