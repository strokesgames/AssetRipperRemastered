namespace UnityEngine;

/// <summary>
/// Mirrors the Unity 6.0 declaration: no <see cref="SerializableAttribute"/>, and a private mask field without <see cref="SerializeField"/>.
/// </summary>
public struct RenderingLayerMask
{
	private uint m_Bits;

	private RenderingLayerMask(uint bits)
	{
		m_Bits = bits;
	}

	public static RenderingLayerMask defaultRenderingLayerMask { get; } = new(1);

	internal const int maxRenderingLayerSize = 32;
}
