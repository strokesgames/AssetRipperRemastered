using AssetRipper.Assets;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Audio;
using AssetRipper.Export.Modules.Models;
using AssetRipper.Export.Modules.Textures;
using AssetRipper.Export.PrimaryContent;
using AssetRipper.GUI.Web.Pages.Assets;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Classes.ClassID_156;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_329;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Classes.ClassID_82;
using AssetRipper.SourceGenerated.Classes.ClassID_83;
using AssetRipper.SourceGenerated.Extensions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using SharpGLTF.Scenes;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using IComponent = AssetRipper.SourceGenerated.Classes.ClassID_2.IComponent;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The <c>asset_save</c> tool, which writes one asset's content to a file, and the content helpers it shares with
/// <c>asset_get</c>.
/// </summary>
/// <remarks>
/// It uses the same decoders as the web interface's image, audio, model, font, video and binary views, and never
/// returns file content in the tool result.
/// </remarks>
[McpServerToolType]
internal sealed class AssetSaveTools
{
	private static readonly string[] Kinds = ["auto", "image", "audio", "model", "font", "video", "text", "yaml", "json", "raw"];

	[McpServerTool(Name = "asset_save", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false)]
	[Description("Write one asset's content to a file: image (png/jpg/bmp/tga/exr), audio (native or wav), model (glb), font, video, text, yaml, json or raw. Returns path and size, never content.")]
	public static CallToolResult AssetSave(
		[Description("Asset id.")] string id,
		[Description("Absolute file path, or an existing folder to save into with the asset's name.")] string path,
		[Description("auto, image, audio, model, font, video, text, yaml, json or raw.")] string kind = "auto",
		[Description("Image: png, jpg, bmp, tga, exr. Audio: wav, or empty for native.")] string? format = null,
		[Description("Replace an existing file.")] bool overwrite = false)
	{
		return McpResults.Run("asset_save", () =>
		{
			McpGameCache cache = McpGame.Require();
			IUnityObjectBase asset = cache.ResolveAsset(id);
			if (!Kinds.Contains(kind))
			{
				throw McpToolException.Invalid($"Unknown kind '{kind}'.", $"Use one of: {string.Join(", ", Kinds)}.");
			}
			if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
			{
				throw McpToolException.Invalid("path must be an absolute file or folder path.");
			}
			string resolvedKind = kind == "auto" ? GetAvailableKinds(asset).FirstOrDefault() ?? "yaml" : kind;
			(byte[] data, string extension, string mime) = GetContent(asset, resolvedKind, format);

			string file = path;
			if (Directory.Exists(path) || path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar))
			{
				file = Path.Join(path, $"{SafeFileName(asset.GetBestName())}.{extension}");
			}
			file = Path.GetFullPath(file);
			if (File.Exists(file) && !overwrite)
			{
				throw new McpToolException(McpErrorCode.Refused, $"'{file}' already exists.", "Pass overwrite=true to replace it.");
			}
			if (Path.GetDirectoryName(file) is { } directory)
			{
				Directory.CreateDirectory(directory);
			}
			File.WriteAllBytes(file, data);

			McpResponse response = new();
			response.Json.WriteStartObject();
			response.Json.WriteString("path", file);
			response.Json.WriteNumber("bytes", data.Length);
			response.Json.WriteString("kind", resolvedKind);
			response.Json.WriteString("mime", mime);
			response.Json.WriteEndObject();
			return response.ToResult();
		});
	}

	/// <summary>
	/// The content kinds available for <paramref name="asset"/>, most specific first.
	/// </summary>
	internal static IEnumerable<string> GetAvailableKinds(IUnityObjectBase asset)
	{
		if (AssetAPI.HasImageData(asset))
		{
			yield return "image";
		}
		if (AssetAPI.HasAudioData(asset))
		{
			yield return "audio";
		}
		if (AssetAPI.HasModelData(asset))
		{
			yield return "model";
		}
		if (AssetAPI.HasFontData(asset))
		{
			yield return "font";
		}
		if (AssetAPI.HasVideoData(asset))
		{
			yield return "video";
		}
		if (AssetAPI.HasText(asset))
		{
			yield return "text";
		}
		if (AssetAPI.HasBinaryData(asset))
		{
			yield return "raw";
		}
	}

	/// <summary>
	/// The references the web interface's Information tab links: GameObject, Script, Transform, Mesh, Shader and others.
	/// </summary>
	internal static IEnumerable<(string Name, IUnityObjectBase Target)> GetKeyReferences(IUnityObjectBase asset)
	{
		switch (asset)
		{
			case IComponent component:
				if (component.GameObject_C2P is { } owner)
				{
					yield return ("gameObject", owner);
				}
				if (component is IMonoBehaviour monoBehaviour && monoBehaviour.ScriptP is { } script)
				{
					yield return ("script", script);
				}
				else if (component is IMeshFilter meshFilter && meshFilter.MeshP is { } mesh)
				{
					yield return ("mesh", mesh);
				}
				else if (component is IAudioSource audioSource && audioSource.AudioClipP is { } clip)
				{
					yield return ("audioClip", clip);
				}
				break;
			case IGameObject gameObject:
				if (gameObject.TryGetComponent(out ITransform? transform))
				{
					yield return ("transform", transform);
				}
				break;
			case IMaterial material:
				if (material.Shader_C21P is { } shader)
				{
					yield return ("shader", shader);
				}
				break;
			case SpriteInformationObject spriteInformation:
				yield return ("texture", spriteInformation.Texture);
				break;
		}
	}

	/// <summary>
	/// Converts an asset to file content.
	/// </summary>
	/// <exception cref="McpToolException">The asset has no content of that kind, or it could not be decoded.</exception>
	internal static (byte[] Data, string Extension, string Mime) GetContent(IUnityObjectBase asset, string kind, string? format)
	{
		switch (kind)
		{
			case "image":
				return GetImage(asset, string.IsNullOrEmpty(format) ? "png" : format);
			case "audio":
				return GetAudio(asset, format);
			case "model":
				return GetModel(asset);
			case "font":
				return GetFont(asset);
			case "video":
				if (asset is IVideoClip videoClip && videoClip.TryGetExtensionFromPath(out string? videoExtension) && videoClip.TryGetContent(out byte[]? content))
				{
					return (content, videoExtension, $"video/{videoExtension}");
				}
				throw NoContent(asset, kind);
			case "text":
				{
					string text = AssetTools.GetText(asset);
					string extension = Path.GetExtension(AssetAPI.GetTextFileName(asset)).TrimStart('.');
					return (Encoding.UTF8.GetBytes(text), extension.Length > 0 ? extension : "txt", "text/plain");
				}
			case "yaml":
				return (Encoding.UTF8.GetBytes(AssetTools.GetYaml(asset)), "asset", "application/yaml");
			case "json":
				{
					using StringWriter writer = new(CultureInfo.InvariantCulture);
					writer.NewLine = "\n";
					asset.WalkStandard(new DefaultJsonWalker(writer));
					return (Encoding.UTF8.GetBytes(writer.ToString()), "json", "application/json");
				}
			case "raw":
				{
					byte[] raw = asset switch
					{
						RawDataObject rawData => rawData.RawData,
						ITexture2D texture => texture.GetImageData(),
						ITerrainData terrainData => MemoryMarshal.AsBytes(terrainData.Heightmap.Heights.GetSpan()).ToArray(),
						_ => [],
					};
					if (raw.Length == 0)
					{
						throw NoContent(asset, kind);
					}
					return (raw, "bytes", "application/octet-stream");
				}
			default:
				throw McpToolException.Invalid($"Unknown kind '{kind}'.");
		}
	}

	private static (byte[], string, string) GetImage(IUnityObjectBase asset, string format)
	{
		if (!ImageExportFormat.TryGetFromExtension(format, out ImageExportFormat imageFormat))
		{
			throw McpToolException.Invalid($"Unknown image format '{format}'.", "Use png, jpg, bmp, tga or exr.");
		}
		DirectBitmap bitmap = asset switch
		{
			IImageTexture texture => TextureConverter.TryConvertToBitmap(texture, out DirectBitmap textureBitmap) ? textureBitmap : DirectBitmap.Empty,
			SpriteInformationObject spriteInformation => TextureConverter.TryConvertToBitmap(spriteInformation.Texture, out DirectBitmap spriteSheet) ? spriteSheet : DirectBitmap.Empty,
			ISprite sprite => SpriteConverter.TryConvertToBitmap(sprite, out DirectBitmap spriteBitmap) ? spriteBitmap : DirectBitmap.Empty,
			ITerrainData terrainData => TerrainHeatmap.GetBitmap(terrainData),
			_ => DirectBitmap.Empty,
		};
		if (bitmap.IsEmpty)
		{
			throw NoContent(asset, "image");
		}
		using MemoryStream stream = new();
		bitmap.Save(stream, imageFormat);
		string extension = format.ToLowerInvariant();
		return (stream.ToArray(), extension, $"image/{extension}");
	}

	private static (byte[], string, string) GetAudio(IUnityObjectBase asset, string? format)
	{
		if (asset is not IAudioClip clip || !AudioClipDecoder.TryDecode(clip, out byte[]? data, out string? extension, out _))
		{
			throw NoContent(asset, "audio");
		}
		if (string.Equals(format, "wav", StringComparison.OrdinalIgnoreCase) && extension is "ogg")
		{
			byte[] wav = AudioConverter.OggToWav(data);
			if (wav.Length > 0)
			{
				return (wav, "wav", "audio/wav");
			}
		}
		return (data, extension, $"audio/{extension}");
	}

	private static (byte[], string, string) GetModel(IUnityObjectBase asset)
	{
		if (asset is not IMesh mesh)
		{
			throw NoContent(asset, "model");
		}
		SceneBuilder sceneBuilder = GlbMeshBuilder.Build(mesh);
		using MemoryStream stream = new();
		if (!GlbWriter.TryWrite(sceneBuilder, stream, out string? error))
		{
			throw new McpToolException(McpErrorCode.Failed, $"The model could not be written: {error}");
		}
		return (stream.ToArray(), "glb", "model/gltf-binary");
	}

	private static (byte[], string, string) GetFont(IUnityObjectBase asset)
	{
		if (asset is not IFont font || font.FontData is not { Length: >= 4 } data)
		{
			throw NoContent(asset, "font");
		}
		(string extension, string mime) = (data[0], data[1], data[2], data[3]) switch
		{
			(0x4F, 0x54, 0x54, 0x4F) => ("otf", "font/otf"),
			(0x00, 0x01, 0x00, 0x00) => ("ttf", "font/ttf"),
			(0x74, 0x74, 0x63, 0x66) => ("ttc", "font/collection"),
			_ => ("dat", "application/octet-stream"),
		};
		return (data, extension, mime);
	}

	private static McpToolException NoContent(IUnityObjectBase asset, string kind)
	{
		return new McpToolException(McpErrorCode.NotFound, $"The {asset.ClassName} has no {kind} content that can be decoded.", "asset_get with view=info lists the available kinds under data.");
	}

	private static string SafeFileName(string name)
	{
		StringBuilder builder = new(name.Length);
		foreach (char c in name)
		{
			builder.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
		}
		return builder.Length == 0 ? "asset" : builder.ToString();
	}
}
