using System.Buffers;
using System.Text;
using System.Text.Json;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// The texts of the viewer page in the language of the program. The scripts have none of their own.
/// </summary>
internal static class SceneViewerTexts
{
	/// <summary>
	/// Makes a JSON object with the name of each text and the text.
	/// </summary>
	public static string ToJson()
	{
		ArrayBufferWriter<byte> output = new();
		using Utf8JsonWriter writer = new(output);
		writer.WriteStartObject();
		writer.WriteString("title"u8, Localization.SceneViewerTitle);
		writer.WriteString("open"u8, Localization.SceneViewerOpen);
		writer.WriteString("show"u8, Localization.SceneViewerShow);
		writer.WriteString("scenes"u8, Localization.SceneViewerScenes);
		writer.WriteString("prefabs"u8, Localization.SceneViewerPrefabs);
		writer.WriteString("objects"u8, Localization.SceneViewerObjects);
		writer.WriteString("prefabs_cut"u8, Localization.SceneViewerPrefabsCut);
		writer.WriteString("filter"u8, Localization.SceneViewerFilter);
		writer.WriteString("back"u8, Localization.SceneViewerBack);
		writer.WriteString("mode_3d"u8, Localization.SceneViewerMode3d);
		writer.WriteString("mode_2d"u8, Localization.SceneViewerMode2d);
		writer.WriteString("light"u8, Localization.SceneViewerLight);
		writer.WriteString("light_bright"u8, Localization.SceneViewerLightBright);
		writer.WriteString("light_game"u8, Localization.SceneViewerLightGame);
		writer.WriteString("light_colors"u8, Localization.SceneViewerLightColors);
		writer.WriteString("fog"u8, Localization.SceneViewerFog);
		writer.WriteString("vertex_colors"u8, Localization.SceneViewerVertexColors);
		writer.WriteString("help"u8, Localization.SceneViewerHelp);
		writer.WriteString("help_text"u8, Localization.SceneViewerHelpText);
		writer.WriteString("search"u8, Localization.SceneViewerSearch);
		writer.WriteString("no_results"u8, Localization.SceneViewerNoResults);
		writer.WriteString("unnamed"u8, Localization.SceneViewerUnnamed);
		writer.WriteString("fly"u8, Localization.SceneViewerFly);
		writer.WriteString("hide"u8, Localization.SceneViewerHide);
		writer.WriteString("unhide"u8, Localization.SceneViewerUnhide);
		writer.WriteString("save"u8, Localization.SceneViewerSave);
		writer.WriteString("save_object"u8, Localization.SceneViewerSaveObject);
		writer.WriteString("save_root"u8, Localization.SceneViewerSaveRoot);
		writer.WriteString("saving"u8, Localization.SceneViewerSaving);
		writer.WriteString("page"u8, Localization.SceneViewerPage);
		writer.WriteString("code"u8, Localization.SceneViewerCode);
		writer.WriteString("code_wait"u8, Localization.SceneViewerCodeWait);
		writer.WriteString("code_busy"u8, Localization.SceneViewerCodeBusy);
		writer.WriteString("copy"u8, Localization.SceneViewerCopy);
		writer.WriteString("close"u8, Localization.SceneViewerClose);
		writer.WriteString("why_off"u8, Localization.SceneViewerWhyOff);
		writer.WriteString("why_parent"u8, Localization.SceneViewerWhyParent);
		writer.WriteString("why_renderer"u8, Localization.SceneViewerWhyRenderer);
		writer.WriteString("why_shadow"u8, Localization.SceneViewerWhyShadow);
		writer.WriteString("why_detail"u8, Localization.SceneViewerWhyDetail);
		writer.WriteString("why_nothing"u8, Localization.SceneViewerWhyNothing);
		writer.WriteString("fields"u8, Localization.SceneViewerFields);
		writer.WriteString("fields_cut"u8, Localization.SceneViewerFieldsCut);
		writer.WriteString("list"u8, Localization.SceneViewerList);
		writer.WriteString("none"u8, Localization.SceneViewerNone);
		writer.WriteString("mesh"u8, Localization.SceneViewerMesh);
		writer.WriteString("materials"u8, Localization.SceneViewerMaterials);
		writer.WriteString("material_note"u8, Localization.SceneViewerMaterialNote);
		writer.WriteString("status"u8, Localization.SceneViewerStatus);
		writer.WriteString("status_drawn"u8, Localization.SceneViewerStatusDrawn);
		writer.WriteString("status_loading"u8, Localization.SceneViewerStatusLoading);
		writer.WriteString("status_textures"u8, Localization.SceneViewerStatusTextures);
		writer.WriteString("missing"u8, Localization.SceneViewerMissing);
		writer.WriteString("missing_terrain"u8, Localization.SceneViewerMissingTerrain);
		writer.WriteString("missing_tilemap"u8, Localization.SceneViewerMissingTilemap);
		writer.WriteString("missing_canvas"u8, Localization.SceneViewerMissingCanvas);
		writer.WriteString("missing_text"u8, Localization.SceneViewerMissingText);
		writer.WriteString("missing_particles"u8, Localization.SceneViewerMissingParticles);
		writer.WriteString("missing_line"u8, Localization.SceneViewerMissingLine);
		writer.WriteString("missing_mask"u8, Localization.SceneViewerMissingMask);
		writer.WriteString("missing_other"u8, Localization.SceneViewerMissingOther);
		writer.WriteString("missing_mesh"u8, Localization.SceneViewerMissingMesh);
		writer.WriteString("missing_texture"u8, Localization.SceneViewerMissingTexture);
		writer.WriteString("text"u8, Localization.SceneViewerText);
		writer.WriteString("text_empty"u8, Localization.SceneViewerTextEmpty);
		writer.WriteString("text_note"u8, Localization.SceneViewerTextNote);
		writer.WriteString("text_script"u8, Localization.SceneViewerTextScript);
		writer.WriteString("text_font"u8, Localization.SceneViewerTextFont);
		writer.WriteString("text_picture"u8, Localization.SceneViewerTextPicture);
		writer.WriteString("text_letters"u8, Localization.SceneViewerTextLetters);
		writer.WriteString("text_rectangle"u8, Localization.SceneViewerTextRectangle);
		writer.WriteString("text_limit"u8, Localization.SceneViewerTextLimit);
		writer.WriteString("text_unsupported"u8, Localization.SceneViewerTextUnsupported);
		writer.WriteString("text_damaged"u8, Localization.SceneViewerTextDamaged);
		writer.WriteString("empty"u8, Localization.SceneViewerEmpty);
		writer.WriteString("to_list"u8, Localization.SceneViewerToList);
		writer.WriteString("no_webgl"u8, Localization.SceneViewerNoWebgl);
		writer.WriteString("gone"u8, Localization.SceneViewerGone);
		writer.WriteString("reload"u8, Localization.SceneViewerReload);
		writer.WriteString("offline"u8, Localization.SceneViewerOffline);
		writer.WriteString("context_lost"u8, Localization.SceneViewerContextLost);
		writer.WriteString("limit"u8, Localization.SceneViewerLimit);
		writer.WriteString("load_rest"u8, Localization.SceneViewerLoadRest);
		writer.WriteEndObject();
		writer.Flush();
		return Encoding.UTF8.GetString(output.WrittenSpan);
	}
}
