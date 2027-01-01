using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_104;
using AssetRipper.SourceGenerated.Classes.ClassID_108;
using AssetRipper.SourceGenerated.Classes.ClassID_20;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_30;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SphericalHarmonicsL2;
using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace AssetRipper.Export.Tests.Models.Viewing.Scene;

/// <summary>
/// The lights, cameras and fog in the description of a scene.
/// </summary>
internal class EnvironmentReaderTests
{
	[Test]
	public async Task LightsHaveTheValuesOfTheGame()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		ILight light = AddLight(game, root, "Lamp", LightType_0.Spot);
		light.Color.SetValues(1, 0.5f, 0.25f, 1);
		light.Intensity = 50;
		light.Range = 12;
		light.SpotAngle = 60;
		light.InnerSpotAngle = 20;

		SceneDescription description = SceneDescription.Build(root);

		await Assert.That(description.Header.GetProperty("lights").GetRawText())
			.IsEqualTo("""[{"object":1,"type":"spot","color":[1,0.5,0.25],"intensity":50,"range":12,"angles":[60,20],"baked":false}]""");
	}

	/// <summary>
	/// JSON has no such numbers, and one of them would cost the whole scene.
	/// </summary>
	[Test]
	public async Task ABrokenNumberInALightIsNotAProblem()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		ILight light = AddLight(game, root, "Lamp", LightType_0.Point);
		light.Intensity = float.NaN;
		light.Range = float.PositiveInfinity;

		JsonElement json = SceneDescription.Build(root).Header.GetProperty("lights")[0];

		using (Assert.Multiple())
		{
			await Assert.That(json.GetProperty("intensity").GetSingle()).IsEqualTo(0);
			await Assert.That(json.GetProperty("range").GetSingle()).IsEqualTo(float.MaxValue);
		}
	}

	[Test]
	public async Task OnlyLightsThatShineAreThere()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		AddLight(game, root, "Sun", LightType_0.Directional);
		AddLight(game, root, "Area", LightType_0.Area);
		AddLight(game, root, "Off", LightType_0.Point).Enabled = 0;
		AddLight(game, root, "Object off", LightType_0.Point).GameObjectP!.SetIsActive(false);

		SceneDescription description = SceneDescription.Build(root);

		await Assert.That(string.Join(", ", description.Header.GetProperty("lights").EnumerateArray().Select(light => light.GetProperty("type").GetString()))).IsEqualTo("directional");
	}

	/// <summary>
	/// Games have lights that only reach the weapon in the hand or the menu, or nothing at all.
	/// </summary>
	[Test]
	public async Task LightsThatReachNothingInThePictureAreNotThere()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		ITransform wall = game.CreateObject("Wall", root);
		wall.GameObject_C4P!.Layer = 9;
		game.AddMesh(wall, game.CreateMesh("Wall"), game.CreateMaterial("Wall"));
		foreach ((string name, uint layers) in ((string, uint)[])[("Everything", uint.MaxValue), ("Nothing", 0), ("Wall", 1 << 9), ("Weapon", 1 << 10), ("Both", 1 << 9 | 1 << 10)])
		{
			ILight light = AddLight(game, root, name, LightType_0.Point);
			light.CullingMask.Bits = layers;
			light.Range = layers;
		}

		SceneDescription description = SceneDescription.Build(root);

		await Assert.That(string.Join(", ", description.Header.GetProperty("lights").EnumerateArray().Select(light => description.Names[light.GetProperty("object").GetInt32()]))).IsEqualTo("Everything, Wall, Both");
	}

	/// <summary>
	/// Unity 2022.3 multiplies the light with 1, 0.2539, 0.0133 for 2000 K. The built-in pipeline only does it with linear intensities, which
	/// also change what an intensity of 0.5 means: half of the light, and not half of the stored color.
	/// </summary>
	[Test]
	[Arguments("", false, 0.8f, 0.6f, 0.5f)]
	[Arguments("", true, 0.4295f, 0.0843f, 0.7297f)]
	[Arguments("UniversalPipeline", false, 0.4295f, 0.0843f, 0.5f)]
	public async Task AWarmLightIsOrange(string pipeline, bool isLinear, float green, float blue, float intensity)
	{
		ModelTestGame game = new();
		IGraphicsSettings settings = game.Collection.CreateGraphicsSettings();
		settings.LightsUseLinearIntensity = isLinear;
		IShader shader = game.Collection.CreateShader();
		shader.ParsedForm!.SubShaders.AddNew().Tags.Tags.Add("RenderPipeline", pipeline);
		IMaterial paint = game.CreateMaterial("Paint");
		paint.Shader_C21P = shader;
		ITransform root = game.CreateObject("Root");
		game.AddMesh(root, game.CreateMesh("Wall"), paint);
		ILight light = AddLight(game, root, "Fire", LightType_0.Point);
		light.Color.SetValues(1, 0.8f, 0.6f, 1);
		light.Intensity = 0.5f;
		light.UseColorTemperature = true;
		light.ColorTemperature = 2000;

		JsonElement json = SceneDescription.Build(root).Header.GetProperty("lights")[0];

		float[] color = json.GetProperty("color").EnumerateArray().Select(channel => channel.GetSingle()).ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(color[0]).IsBetween(0.999f, 1.001f);
			await Assert.That(color[1]).IsBetween(green - 0.01f, green + 0.01f);
			// So little blue is a rounding error of the formula, and nobody sees it.
			await Assert.That(color[2]).IsBetween(blue - 0.02f, blue + 0.02f);
			await Assert.That(json.GetProperty("intensity").GetSingle()).IsBetween(intensity - 0.001f, intensity + 0.001f);
		}
	}

	/// <summary>
	/// These are the numbers of Mathf.CorrelatedColorTemperatureToRGB in Unity 2022.3.
	/// </summary>
	[Test]
	[Arguments(1500f, 1f, 0.1469f, 0f)]
	[Arguments(2700f, 1f, 0.3989f, 0.0963f)]
	[Arguments(5000f, 1f, 0.78f, 0.6195f)]
	[Arguments(6500f, 1f, 0.9434f, 0.9828f)]
	[Arguments(10000f, 0.6029f, 0.7101f, 1f)]
	[Arguments(40000f, 0.3291f, 0.5028f, 1f)]
	[Arguments(float.NaN, 1f, 0.9434f, 0.9828f)]
	[Arguments(float.PositiveInfinity, 1f, 0.9434f, 0.9828f)]
	public async Task ATemperatureHasTheColorOfUnity(float kelvin, float red, float green, float blue)
	{
		Vector3 warmth = LampReader.GetWarmth(kelvin);

		await Assert.That(Vector3.Distance(warmth, new Vector3(red, green, blue))).IsLessThan(0.05f).Because(warmth.ToString());
	}

	/// <summary>
	/// A mixed light still shines while the game runs, except in the mode that puts all of it into the light maps.
	/// </summary>
	[Test]
	[Arguments(LightmapBakeType.Baked, MixedLightingMode.IndirectOnly, true, true)]
	[Arguments(LightmapBakeType.Baked, MixedLightingMode.IndirectOnly, false, false)]
	[Arguments(LightmapBakeType.Mixed, MixedLightingMode.Shadowmask, true, false)]
	[Arguments(LightmapBakeType.Mixed, MixedLightingMode.Subtractive, true, true)]
	[Arguments(LightmapBakeType.Dynamic, MixedLightingMode.Subtractive, false, false)]
	public async Task ABakedLightIsMarked(LightmapBakeType type, MixedLightingMode mode, bool isBaked, bool expected)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		ILight light = AddLight(game, root, "Lamp", LightType_0.Point);
		light.BakingOutput!.IsBaked = isBaked;
		light.BakingOutput.LightmapBakeMode!.SetValues((int)type, (int)mode);

		await Assert.That(SceneDescription.Build(root).Header.GetProperty("lights")[0].GetProperty("baked").GetBoolean()).IsEqualTo(expected);
	}

	[Test]
	[Arguments(LightmappingMode.Baked, true, true)]
	[Arguments(LightmappingMode.Baked, false, false)]
	[Arguments(LightmappingMode.Mixed, true, false)]
	public async Task ABakedLightOfAnOldVersionIsMarked(LightmappingMode mode, bool isInLightmaps, bool expected)
	{
		ModelTestGame game = new(UnityVersion.Parse("5.3.0f4"));
		ITransform root = game.CreateObject("Root");
		ILight light = AddLight(game, root, "Lamp", LightType_0.Spot);
		light.Lightmapping = (int)mode;
		light.ActuallyLightmapped = isInLightmaps;
		light.SpotAngle = 60;

		JsonElement json = SceneDescription.Build(root).Header.GetProperty("lights")[0];

		using (Assert.Multiple())
		{
			await Assert.That(json.GetProperty("baked").GetBoolean()).IsEqualTo(expected);
			await Assert.That(json.GetProperty("angles")[1].GetSingle()).IsBetween(45.0f, 45.1f).Because("tan(30) * 46 / 64 is the tangent of 22.5");
		}
	}

	[Test]
	public async Task TheMainCameraIsTheFirstOne()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		AddCamera(game, root, "Mirror").TargetTexture_C20P = game.Collection.CreateRenderTexture();
		AddCamera(game, root, "Off").Enabled_C20 = 0;
		AddCamera(game, root, "Second");
		ICamera main = AddCamera(game, root, "Main");
		main.GameObject_C20P!.TagString = "MainCamera";
		main.Orthographic_C20 = true;
		main.Orthographic_size_C20 = 5;
		main.Field_of_view_C20 = 60;

		SceneDescription description = SceneDescription.Build(root);

		JsonElement cameras = description.Header.GetProperty("cameras");
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(", ", cameras.EnumerateArray().Select(camera => description.Names[camera.GetProperty("object").GetInt32()]))).IsEqualTo("Main, Second, Mirror");
			await Assert.That(cameras[0].GetRawText()).IsEqualTo("""{"object":4,"fov":60,"orthographic":true,"size":5}""");
		}
	}

	[Test]
	[Arguments(true, 3)]
	[Arguments(false, 0)]
	public async Task FogAndAmbientLightAreThere(bool hasFog, int expectedMode)
	{
		ModelTestGame game = new();
		IRenderSettings settings = game.Collection.CreateRenderSettings();
		settings.Fog = hasFog;
		settings.FogMode = 3;
		settings.FogColor.SetValues(0.5f, 0.25f, 0, 1);
		settings.FogDensity = 0.125f;
		settings.LinearFogEnd = 300;
		settings.AmbientMode = 1;
		settings.AmbientIntensity = 2;
		settings.AmbientSkyColor!.SetValues(1, 0, 0, 1);
		settings.AmbientEquatorColor!.SetValues(0, 1, 0, 1);
		settings.AmbientGroundColor!.SetValues(0, 0, 1, 1);

		SceneDescription description = SceneDescription.Build(game, game.CreateObject("Root"));

		await Assert.That(description.Header.GetProperty("environment").GetRawText())
			.IsEqualTo($$$"""{"ambient":1,"sky":[1,0,0],"equator":[0,1,0],"ground":[0,0,1],"ambientIntensity":2,"fog":{"mode":{{{expectedMode}}},"color":[0.5,0.25,0],"density":0.125,"start":0,"end":300}}""");
	}

	/// <summary>
	/// With a sky box, the three colors of the settings mean nothing. The light is in a probe, one channel here for each kind of number.
	/// </summary>
	[Test]
	public async Task TheLightOfASkyBoxComesFromItsProbe()
	{
		ModelTestGame game = new();
		IRenderSettings settings = game.Collection.CreateRenderSettings();
		settings.AmbientMode = 0;
		settings.AmbientIntensity = 1;
		settings.AmbientSkyColor!.SetValues(1, 0, 1, 1);
		SphericalHarmonicsL2_5 probe = settings.AmbientProbe!;
		// Red: the same from everywhere, and more from above.
		(probe.Sh__0_, probe.Sh__1_) = (0.5f, 0.25f);
		// Green: more along the z axis.
		(probe.Sh__9_, probe.Sh_15_) = (0.3f, 0.1f);
		// Blue: more along the x axis, less along the y axis.
		(probe.Sh_18_, probe.Sh_26_) = (0.5f, 0.1f);

		JsonElement environment = SceneDescription.Build(game, game.CreateObject("Root")).Header.GetProperty("environment");

		using (Assert.Multiple())
		{
			await Assert.That(GetLight(environment, "sky")).IsEqualTo("0.750 0.200 0.400");
			await Assert.That(GetLight(environment, "equator")).IsEqualTo("0.500 0.350 0.550");
			await Assert.That(GetLight(environment, "ground")).IsEqualTo("0.250 0.200 0.400");
			await Assert.That(environment.GetProperty("ambient").GetInt32()).IsEqualTo(0);
		}
	}

	/// <summary>
	/// A game that was built without the light of its sky has a probe full of zeros. With an intensity of 0, the numbers are not even numbers.
	/// </summary>
	[Test]
	[Arguments(0f)]
	[Arguments(float.NaN)]
	public async Task ASkyWithoutLightIsDark(float value)
	{
		ModelTestGame game = new();
		IRenderSettings settings = game.Collection.CreateRenderSettings();
		settings.AmbientMode = 0;
		settings.AmbientSkyColor!.SetValues(1, 0, 1, 1);
		settings.AmbientProbe!.Sh__0_ = value;

		JsonElement environment = SceneDescription.Build(game, game.CreateObject("Root")).Header.GetProperty("environment");

		await Assert.That(environment.GetProperty("sky").GetRawText()).IsEqualTo("[0,0,0]");
	}

	[Test]
	public async Task APrefabHasNeutralLight()
	{
		SceneDescription description = SceneDescription.Build(new ModelTestGame().CreateObject("Root"));

		await Assert.That(description.Header.GetProperty("environment").GetRawText())
			.IsEqualTo("""{"ambient":3,"sky":[0.2,0.2,0.2],"equator":[0.2,0.2,0.2],"ground":[0.2,0.2,0.2],"ambientIntensity":1,"fog":{"mode":0,"color":[0.5,0.5,0.5],"density":0.01,"start":0,"end":300}}""");
	}

	/// <summary>
	/// Gets a color as linear light, like the browser.
	/// </summary>
	private static string GetLight(JsonElement environment, string name)
	{
		return string.Join(' ', environment.GetProperty(name).EnumerateArray().Select(value => MathF.Pow(value.GetSingle(), 2.2f).ToString("F3", CultureInfo.InvariantCulture)));
	}

	private static ILight AddLight(ModelTestGame game, ITransform root, string name, LightType_0 type)
	{
		ILight light = ModelTestGame.AddComponent(game.CreateObject(name, root), ClassIDType.Light, game.Collection.CreateLight());
		light.Enabled = 1;
		light.TypeE = type;
		light.CullingMask.Bits = uint.MaxValue;
		return light;
	}

	private static ICamera AddCamera(ModelTestGame game, ITransform root, string name)
	{
		ICamera camera = ModelTestGame.AddComponent(game.CreateObject(name, root), ClassIDType.Camera, game.Collection.CreateCamera());
		camera.Enabled_C20 = 1;
		return camera;
	}
}
