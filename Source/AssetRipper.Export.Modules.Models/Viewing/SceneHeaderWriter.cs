using AssetRipper.Export.Modules.Models.Viewing.Texts;
using System.Buffers;
using System.Numerics;
using System.Text.Json;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Writes the header of a scene. All of its numbers are finite, because JSON has no others.
/// </summary>
internal static class SceneHeaderWriter
{
	/// <summary>
	/// The most objects of one kind that the page lists as missing. The count is always the true one.
	/// </summary>
	private const int MaxMissingObjects = 200;

	public const string BuiltInPipeline = "builtin";

	/// <summary>
	/// Writes the JSON.
	/// </summary>
	/// <param name="content">The scene.</param>
	/// <param name="classes">The names of the classes. Their place is their number.</param>
	/// <param name="output">Where to write to.</param>
	public static void Write(SceneContent content, IReadOnlyList<string> classes, IBufferWriter<byte> output)
	{
		using Utf8JsonWriter json = new(output);
		json.WriteStartObject();
		WriteName(json, content.Name);
		json.WriteBoolean("prefab"u8, content.IsPrefab);
		json.WriteString("token"u8, content.Token);
		json.WriteBoolean("linear"u8, content.IsLinear);
		json.WriteString("pipeline"u8, content.Pipeline);

		json.WriteStartObject("counts"u8);
		json.WriteNumber("objects"u8, content.Walk.Count);
		json.WriteNumber("renderers"u8, content.Groups.Count);
		json.WriteNumber("shown"u8, content.Groups.ShownCount);
		json.WriteEndObject();

		WriteList(json, "classes"u8, classes, json.WriteStringValue);
		WriteList(json, "chunks"u8, content.Chunks, chunk => WriteChunk(json, chunk));
		WriteGroups(json, content.Groups.Groups);
		if (content.Groups.MiddleOrder > 0)
		{
			json.WriteNumber("middle"u8, content.Groups.MiddleOrder);
		}
		WriteList(json, "materials"u8, content.Materials.Materials, material => WriteMaterial(json, material, content.Materials.GetTexture(material)));
		WriteList(json, "textures"u8, content.Materials.Textures, texture => WriteTexture(json, SceneMaterials.GetInfo(texture)));
		WriteNumbers(json, "lightmaps"u8, content.Lightmaps);
		WriteList(json, "lights"u8, content.Lights, light => WriteLight(json, light));
		WriteList(json, "cameras"u8, content.Cameras, camera => WriteCamera(json, camera));
		WriteEnvironment(json, content.Environment);
		WriteList(json, "missing"u8, content.Missing, missing => WriteMissing(json, missing));
		json.WriteEndObject();
	}

	/// <summary>
	/// Finds the render pipeline of the game, which decides how lights work. Every material has one vote.
	/// </summary>
	internal static string GetPipeline(IEnumerable<ViewerMaterial> materials)
	{
		return materials
			.GroupBy(static material => material.Pipeline switch
			{
				"UniversalPipeline" or "LightweightPipeline" => "urp",
				"HDRenderPipeline" => "hdrp",
				_ => BuiltInPipeline,
			})
			.OrderByDescending(static votes => votes.Count())
			// A shader for one of the others proves more than a shader that does not say it.
			.ThenBy(static votes => votes.Key == BuiltInPipeline)
			.FirstOrDefault()?.Key ?? BuiltInPipeline;
	}

	private static void WriteChunk(Utf8JsonWriter json, MeshChunk chunk)
	{
		json.WriteStartObject();
		json.WriteNumber("bytes"u8, chunk.Size);
		json.WriteBoolean("shown"u8, chunk.IsShown);
		WriteNumbers(json, "meshes"u8, chunk.Meshes);
		json.WriteEndObject();
	}

	/// <summary>
	/// Writes a group as an array of numbers, because a scene can have thousands of them.
	/// </summary>
	private static void WriteGroups(Utf8JsonWriter json, IReadOnlyList<RendererGroup> groups)
	{
		json.WriteStartArray("groups"u8);
		int first = 0;
		foreach (RendererGroup group in groups)
		{
			json.WriteStartArray();
			json.WriteNumberValue(group.Look.Mesh);
			json.WriteNumberValue(first);
			json.WriteNumberValue(group.Instances.Count);
			json.WriteNumberValue(group.ShownCount);
			json.WriteNumberValue(group.Look.Lightmap);
			json.WriteNumberValue(group.Look.IsMirrored ? 1 : 0);
			json.WriteNumberValue(group.Order);
			foreach ((int subMesh, int material) in group.Look.Parts.Items)
			{
				json.WriteNumberValue(subMesh);
				json.WriteNumberValue(material);
			}
			json.WriteEndArray();
			first += group.Instances.Count;
		}
		json.WriteEndArray();
	}

	private static void WriteMaterial(Utf8JsonWriter json, ViewerMaterial material, int texture)
	{
		json.WriteStartObject();
		WriteName(json, material.Name);
		json.WriteString("shader"u8, SceneDescriptionWriter.CutName(material.Shader));
		Vector3 color = LimitColor(new Vector3(material.Color.X, material.Color.Y, material.Color.Z));
		WriteFloats(json, "color"u8, color.X, color.Y, color.Z, material.Color.W);
		json.WriteNumber("texture"u8, texture);
		WriteFloats(json, "st"u8, material.TilingAndOffset.X, material.TilingAndOffset.Y, material.TilingAndOffset.Z, material.TilingAndOffset.W);
		WriteNumbers(json, "blend"u8, [material.SourceBlend, material.DestinationBlend]);
		json.WriteNumber("cull"u8, material.Cull);
		json.WriteBoolean("depth"u8, material.WritesDepth);
		WriteFloat(json, "cutoff"u8, material.Cutoff);
		json.WriteNumber("queue"u8, material.Queue);
		json.WriteBoolean("unlit"u8, material.IsUnlit);
		TextLookWriter.Write(json, material.Text);
		json.WriteBoolean("baked"u8, material.HasOnlyBakedLight);
		json.WriteEndObject();
	}

	/// <summary>
	/// Brings a color that glows back into the range that a picture can have, without changing its hue.
	/// </summary>
	internal static Vector3 LimitColor(Vector3 color)
	{
		color = new Vector3(ViewerFormat.Finite(color.X), ViewerFormat.Finite(color.Y), ViewerFormat.Finite(color.Z));
		float largest = Math.Max(color.X, Math.Max(color.Y, color.Z));
		return largest > 1 ? color / largest : color;
	}

	private static void WriteTexture(Utf8JsonWriter json, ViewerTextureInfo info)
	{
		json.WriteStartObject();
		WriteName(json, info.Name);
		json.WriteString("format"u8, info.Format);
		json.WriteNumber("w"u8, info.Width);
		json.WriteNumber("h"u8, info.Height);
		json.WriteNumber("levels"u8, info.Levels);
		json.WriteNumber("bits"u8, info.Bits);
		WriteNumbers(json, "wrap"u8, [info.WrapU, info.WrapV]);
		json.WriteBoolean("point"u8, info.IsPoint);
		json.WriteString("encoding"u8, info.Encoding);
		json.WriteEndObject();
	}

	private static void WriteLight(Utf8JsonWriter json, SceneLight light)
	{
		json.WriteStartObject();
		json.WriteNumber("object"u8, light.Object);
		json.WriteString("type"u8, light.Type);
		WriteColor(json, "color"u8, light.Color);
		WriteFloat(json, "intensity"u8, light.Intensity);
		WriteFloat(json, "range"u8, light.Range);
		WriteFloats(json, "angles"u8, light.Angles.X, light.Angles.Y);
		json.WriteBoolean("baked"u8, light.IsBaked);
		json.WriteEndObject();
	}

	private static void WriteCamera(Utf8JsonWriter json, SceneCamera camera)
	{
		json.WriteStartObject();
		json.WriteNumber("object"u8, camera.Object);
		WriteFloat(json, "fov"u8, camera.FieldOfView);
		json.WriteBoolean("orthographic"u8, camera.IsOrthographic);
		WriteFloat(json, "size"u8, camera.Size);
		json.WriteEndObject();
	}

	private static void WriteEnvironment(Utf8JsonWriter json, SceneEnvironment environment)
	{
		json.WriteStartObject("environment"u8);
		json.WriteNumber("ambient"u8, environment.AmbientMode);
		WriteColor(json, "sky"u8, environment.Sky);
		WriteColor(json, "equator"u8, environment.Equator);
		WriteColor(json, "ground"u8, environment.Ground);
		WriteFloat(json, "ambientIntensity"u8, environment.AmbientIntensity);
		json.WriteStartObject("fog"u8);
		json.WriteNumber("mode"u8, environment.Fog.Mode);
		WriteColor(json, "color"u8, environment.Fog.Color);
		WriteFloat(json, "density"u8, environment.Fog.Density);
		WriteFloat(json, "start"u8, environment.Fog.Start);
		WriteFloat(json, "end"u8, environment.Fog.End);
		json.WriteEndObject();
		json.WriteEndObject();
	}

	private static void WriteMissing(Utf8JsonWriter json, MissingPart missing)
	{
		json.WriteStartObject();
		json.WriteString("kind"u8, missing.Kind);
		json.WriteNumber("count"u8, missing.Objects.Count);
		WriteNumbers(json, "objects"u8, missing.Objects.Take(MaxMissingObjects));
		if (missing.Reasons.Count > 0)
		{
			WriteList(json, "reasons"u8, missing.Reasons.Take(MaxMissingObjects), json.WriteStringValue);
		}
		json.WriteEndObject();
	}

	private static void WriteName(Utf8JsonWriter json, string name)
	{
		json.WriteString("name"u8, SceneDescriptionWriter.CutName(name));
	}

	private static void WriteFloat(Utf8JsonWriter json, ReadOnlySpan<byte> name, float value)
	{
		json.WriteNumber(name, ViewerFormat.Finite(value));
	}

	private static void WriteColor(Utf8JsonWriter json, ReadOnlySpan<byte> name, Vector3 color)
	{
		WriteFloats(json, name, color.X, color.Y, color.Z);
	}

	private static void WriteFloats(Utf8JsonWriter json, ReadOnlySpan<byte> name, params ReadOnlySpan<float> values)
	{
		json.WriteStartArray(name);
		foreach (float value in values)
		{
			json.WriteNumberValue(ViewerFormat.Finite(value));
		}
		json.WriteEndArray();
	}

	private static void WriteNumbers(Utf8JsonWriter json, ReadOnlySpan<byte> name, IEnumerable<int> values)
	{
		json.WriteStartArray(name);
		foreach (int value in values)
		{
			json.WriteNumberValue(value);
		}
		json.WriteEndArray();
	}

	private static void WriteList<T>(Utf8JsonWriter json, ReadOnlySpan<byte> name, IEnumerable<T> items, Action<T> write)
	{
		json.WriteStartArray(name);
		foreach (T item in items)
		{
			write(item);
		}
		json.WriteEndArray();
	}
}
