using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedShaderRTBlendState;
using AssetRipper.SourceGenerated.Subclasses.SerializedShaderState;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Target;

/// <summary>
/// Recovers the Universal target settings from the compiled passes: render state, pass list and the properties the target
/// adds when materials may override it.
/// </summary>
/// <remarks>
/// The mapping inverts <c>UniversalTarget.UberSwitchedRenderState</c>: an opaque surface blends One Zero; Alpha blends
/// SrcAlpha (or One when the specular highlights are preserved) OneMinusSrcAlpha; Premultiply One OneMinusSrcAlpha; Additive
/// SrcAlpha (or One) One; Multiply DstColor Zero. Cull Back, Front and Off are the render faces Front, Back and Both. When a
/// state is a property reference (<c>[_SrcBlend]</c>), the graph allowed material overrides and the defaults of the injected
/// properties hold the settings.
/// </remarks>
internal static class GraphTargetReader
{
	/// <summary>
	/// Reads the target settings of <paramref name="shader"/>.
	/// </summary>
	public static GraphTargetSettings Read(ISerializedShader shader, GraphTargetKind kind)
	{
		GraphTargetSettings settings = new();
		settings.Kind = kind;
		ISerializedPass? forward = GraphPasses.FindForward(shader);
		if (forward is null)
		{
			settings.Notes.Add("No forward pass; the target settings are Shader Graph's defaults.");
			return settings;
		}

		ISerializedShaderState state = forward.State;
		ISerializedShaderRTBlendState blend = state.RtBlend0;
		settings.AllowMaterialOverride = blend.SourceBlend.HasName || blend.DestinationBlend.HasName || state.Culling.HasName || state.ZWrite.HasName;
		settings.CastShadows = GraphPasses.Find(shader, ["ShadowCaster"], []) is not null;

		if (settings.AllowMaterialOverride)
		{
			ReadOverrideDefaults(shader, settings);
			settings.Notes.Add("The forward pass reads its render state from material properties, so Allow Material Override is on and the settings are the defaults of those properties.");
			return settings;
		}

		ApplyRenderState(settings, blend.SrcBlendValue, blend.DestBlendValue, state.CullingValue, state.ZTestValue, state.ZWriteValue);
		return settings;
	}

	/// <summary>
	/// Sets the surface type, blending mode, render face and depth settings from the forward pass's fixed render state.
	/// </summary>
	public static void ApplyRenderState(GraphTargetSettings settings, BlendMode source, BlendMode destination, CullMode cull, ZTest zTest, ZWrite depthWrite)
	{
		if (source == BlendMode.One && destination == BlendMode.Zero)
		{
			settings.SurfaceType = 0;
		}
		else
		{
			settings.SurfaceType = 1;
			switch (destination)
			{
				case BlendMode.OneMinusSrcAlpha when source == BlendMode.SrcAlpha:
					settings.AlphaMode = 0;
					settings.BlendModePreserveSpecular = false;
					break;
				case BlendMode.OneMinusSrcAlpha:
					// One OneMinusSrcAlpha is Premultiply, or Alpha with preserved specular on Lit; Shader Graph's default for new Lit graphs is the latter.
					settings.AlphaMode = settings.Kind == GraphTargetKind.UniversalLit ? 0 : 1;
					settings.BlendModePreserveSpecular = true;
					if (settings.Kind == GraphTargetKind.UniversalLit)
					{
						settings.Notes.Add("Blend One OneMinusSrcAlpha is read as Alpha with Preserve Specular Lighting; it could also have been Premultiply.");
					}
					break;
				case BlendMode.One:
					settings.AlphaMode = 2;
					settings.BlendModePreserveSpecular = source == BlendMode.One;
					break;
				case BlendMode.Zero when source == BlendMode.DstColor:
					settings.AlphaMode = 3;
					break;
				default:
					settings.Notes.Add($"Blend {source} {destination} is not one of Shader Graph's modes; Alpha is used.");
					break;
			}
		}

		settings.RenderFace = cull switch
		{
			CullMode.Off => 0,
			CullMode.Front => 1,
			_ => 2,
		};
		settings.ZTestMode = zTest == ZTest.Disabled ? 4 : (int)zTest;
		bool zWrite = depthWrite == ZWrite.On;
		bool automatic = settings.SurfaceType == 0 ? zWrite : !zWrite;
		settings.ZWriteControl = automatic ? 0 : zWrite ? 1 : 2;
	}

	private static void ReadOverrideDefaults(ISerializedShader shader, GraphTargetSettings settings)
	{
		Dictionary<string, float> defaults = new(StringComparer.Ordinal);
		foreach (ISerializedProperty property in shader.PropInfo.Props)
		{
			defaults[property.Name.String] = property.DefValue_0_;
		}
		settings.SurfaceType = (int)defaults.GetValueOrDefault("_Surface", 0);
		settings.AlphaMode = (int)defaults.GetValueOrDefault("_Blend", 0);
		settings.AlphaClip = defaults.GetValueOrDefault("_AlphaClip", 0) != 0;
		settings.RenderFace = (int)defaults.GetValueOrDefault("_Cull", 2);
		settings.ZTestMode = (int)defaults.GetValueOrDefault("_ZTest", 4);
		settings.ZWriteControl = (int)defaults.GetValueOrDefault("_ZWriteControl", 0);
		settings.CastShadows = defaults.GetValueOrDefault("_CastShadows", settings.CastShadows ? 1 : 0) != 0;
		settings.ReceiveShadows = defaults.GetValueOrDefault("_ReceiveShadows", 1) != 0;
		settings.WorkflowMode = (int)defaults.GetValueOrDefault("_WorkflowMode", 1);
		settings.BlendModePreserveSpecular = defaults.GetValueOrDefault("_BlendModePreserveSpecular", 1) != 0;
	}
}
