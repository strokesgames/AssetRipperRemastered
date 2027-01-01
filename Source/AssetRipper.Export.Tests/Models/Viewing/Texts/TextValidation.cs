using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Logging;
using AssetRipper.IO.Files;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// Writes down where the letters of all texts of a real game are, so that they can be compared with the ones that Unity makes.
/// </summary>
/// <remarks>
/// <c>ASSETRIPPER_TEXT_INPUT</c> is the game and <c>ASSETRIPPER_TEXT_OUTPUT</c> the file to write. <c>ASSETRIPPER_TEXT_SCENE</c> chooses one
/// scene by its name. The file has texts of the game.
/// </remarks>
internal class TextValidation
{
	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task LettersAreWrittenDown()
	{
		string? input = Environment.GetEnvironmentVariable("ASSETRIPPER_TEXT_INPUT");
		string? output = Environment.GetEnvironmentVariable("ASSETRIPPER_TEXT_OUTPUT");
		string? only = Environment.GetEnvironmentVariable("ASSETRIPPER_TEXT_SCENE");
		if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(output))
		{
			Skip.Test("ASSETRIPPER_TEXT_INPUT and ASSETRIPPER_TEXT_OUTPUT are not set.");
		}

		Logger.Add(new FileLogger(output + ".log"));
		GameData game = new ExportHandler(new FullConfiguration()).LoadAndProcess([input], LocalFileSystem.Instance);
		int count = 0;
		using (FileStream stream = File.Create(output))
		using (Utf8JsonWriter json = new(stream))
		{
			json.WriteStartArray();
			foreach (SceneDefinition scene in game.GameBundle.Scenes)
			{
				if (!string.IsNullOrEmpty(only) && scene.Name != only)
				{
					continue;
				}
				SceneWalk walk = new(scene.Assets.OfType<IGameObject>().Select(static gameObject => gameObject.TryGetComponent<ITransform>()).OfType<ITransform>().Where(static transform => transform.Father_C4P is null));
				SceneMaterials materials = new();
				Stopwatch watch = Stopwatch.StartNew();
				SceneTexts texts = SceneTextReader.Read(walk, materials);
				json.WriteStartObject();
				json.WriteString("scene", scene.Name);
				json.WriteNumber("milliseconds", watch.ElapsedMilliseconds);
				watch.Restart();
				SceneTextReader.Read(walk, new SceneMaterials());
				json.WriteNumber("millisecondsAgain", watch.ElapsedMilliseconds);
				json.WriteStartArray("texts");
				foreach (ViewerText text in texts.Texts)
				{
					count++;
					Write(json, walk, materials, text, texts.Drawables.FirstOrDefault(drawable => ReferenceEquals(drawable.Text, text)));
				}
				json.WriteEndArray();
				json.WriteEndObject();
			}
			json.WriteEndArray();
		}
		await Assert.That(count).IsGreaterThan(0);
	}

	private static void Write(Utf8JsonWriter json, SceneWalk walk, SceneMaterials materials, ViewerText text, TextDrawable? drawable)
	{
		json.WriteStartObject();
		json.WriteString("name", walk.Objects[text.Object].Name.String);
		json.WriteString("path", string.Join('/', GetNames(walk, text.Object).Reverse()));
		json.WriteString("kind", text.Kind.ToString());
		json.WriteString("text", text.Value);
		json.WriteNumber("size", text.Size);
		json.WriteBoolean("shown", text.IsShown);
		json.WriteString("problem", text.Problem.ToString());
		json.WriteString("missing", text.MissingLetters);
		if (drawable is not null)
		{
			json.WriteNumber("alpha", drawable.Alpha);
			json.WriteStartArray("parts");
			foreach ((_, int number) in drawable.Parts.Items)
			{
				ViewerMaterial material = materials.Materials[number];
				json.WriteStartObject();
				json.WriteString("material", material.Name);
				json.WriteString("shader", material.Shader);
				json.WriteString("texture", material.Texture?.Texture.Name.String);
				json.WriteString("look", material.Text?.ToString());
				json.WriteEndObject();
			}
			json.WriteEndArray();
			json.WriteStartArray("letters");
			foreach (TextLetter letter in drawable.Geometry.Letters)
			{
				json.WriteStartArray();
				json.WriteNumberValue(letter.Index);
				json.WriteNumberValue(letter.Part);
				foreach (Vector3 corner in (Vector3[])[letter.BottomLeft, letter.TopLeft, letter.TopRight, letter.BottomRight])
				{
					json.WriteNumberValue(corner.X);
					json.WriteNumberValue(corner.Y);
				}
				WriteVector(json, letter.Picture);
				WriteVector(json, letter.Colors.BottomLeft);
				WriteVector(json, letter.Colors.TopLeft);
				WriteVector(json, letter.Colors.TopRight);
				WriteVector(json, letter.Colors.BottomRight);
				json.WriteNumberValue(letter.IsBold ? 1 : 0);
				json.WriteEndArray();
			}
			json.WriteEndArray();
		}
		json.WriteEndObject();
	}

	private static void WriteVector(Utf8JsonWriter json, Vector4 vector)
	{
		json.WriteNumberValue(vector.X);
		json.WriteNumberValue(vector.Y);
		json.WriteNumberValue(vector.Z);
		json.WriteNumberValue(vector.W);
	}

	private static IEnumerable<string> GetNames(SceneWalk walk, int index)
	{
		for (int i = index; i >= 0; i = walk.Parents[i])
		{
			yield return walk.Objects[i].Name.String;
		}
	}
}
