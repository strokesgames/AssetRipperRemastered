using AssetRipper.Export.Modules.Models.Viewing.Texts;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The look of a material, as far as the viewer draws it.
/// </summary>
public sealed record class ViewerMaterial
{
	private const int BlendOne = 1;
	private const int BlendZero = 0;
	private const int CullBack = 2;
	private const int GeometryQueue = 2000;

	/// <summary>
	/// Light grey and solid, for objects without a material.
	/// </summary>
	public static ViewerMaterial Default { get; } = new();

	/// <summary>
	/// The name of the material.
	/// </summary>
	public string Name { get; init; } = "";

	/// <summary>
	/// The name of the shader.
	/// </summary>
	public string Shader { get; init; } = "";

	/// <summary>
	/// The tag RenderPipeline of the shader: empty, UniversalPipeline or HDRenderPipeline.
	/// </summary>
	public string Pipeline { get; init; } = "";

	/// <summary>
	/// The color as stored in the game.
	/// </summary>
	public Vector4 Color { get; init; } = new(0.8f, 0.8f, 0.8f, 1);

	/// <summary>
	/// The name of the property that <see cref="Color"/> comes from, or null.
	/// </summary>
	public string? ColorProperty { get; init; }

	/// <summary>
	/// The picture, or null when the shader does not say which one it is.
	/// </summary>
	public ViewerTexture? Texture { get; init; }

	/// <summary>
	/// The name of the property that <see cref="Texture"/> comes from, or null.
	/// </summary>
	public string? TextureProperty { get; init; }

	/// <summary>
	/// The number of the texture coordinate whose third part says which layer of the texture array a triangle has, or null when
	/// all of them have the one of the material.
	/// </summary>
	public int? LayerCoordinate { get; init; }

	/// <summary>
	/// The scale x and y and the offset x and y of the picture.
	/// </summary>
	public Vector4 TilingAndOffset { get; init; } = new(1, 1, 0, 0);

	/// <summary>
	/// The factor for the new color, a number of Unity's BlendMode.
	/// </summary>
	public int SourceBlend { get; init; } = BlendOne;

	/// <summary>
	/// The factor for the color behind it, a number of Unity's BlendMode.
	/// </summary>
	public int DestinationBlend { get; init; } = BlendZero;

	/// <summary>
	/// The faces that are not drawn: 0 none, 1 front, 2 back.
	/// </summary>
	public int Cull { get; init; } = CullBack;

	/// <summary>
	/// Whether it hides what is behind it.
	/// </summary>
	public bool WritesDepth { get; init; } = true;

	/// <summary>
	/// Pixels with less alpha are not drawn. 0 means that all are.
	/// </summary>
	public float Cutoff { get; init; }

	/// <summary>
	/// The render queue.
	/// </summary>
	public int Queue { get; init; } = GeometryQueue;

	/// <summary>
	/// Whether light does not change it.
	/// </summary>
	public bool IsUnlit { get; init; }

	/// <summary>
	/// How the letters of a text are drawn, or null for everything else.
	/// </summary>
	public TextLook? Text { get; init; }

	/// <summary>
	/// Whether only a light map gives it light, and no lamp, no sun and no ambient light.
	/// </summary>
	public bool HasOnlyBakedLight { get; init; }
}
