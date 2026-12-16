using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

/// <summary>
/// Reads the camera-relative positions of the High Definition Render Pipeline, which renders world positions relative to the
/// camera: its object-to-world transform subtracts the camera position, and its view-projection matrix expects such positions.
/// </summary>
internal static class CameraRelativePositions
{
	/// <summary>
	/// The names HDRP gives the camera position: <c>_WorldSpaceCameraPos_Internal</c> from HDRP 14, <c>_WorldSpaceCameraPos</c> before.
	/// </summary>
	public static readonly string[] CameraNames = ["_WorldSpaceCameraPos_Internal", "_WorldSpaceCameraPos"];

	/// <summary>
	/// The view-projection matrices of the pipelines: Universal's and HDRP's camera-relative one.
	/// </summary>
	public static readonly string[] ClipMatrices = ["unity_MatrixVP", "_ViewProjMatrix"];

	/// <summary>
	/// For a sum that subtracts component <paramref name="component"/> of the camera position, the sum without that term, which is
	/// the absolute world position the camera-relative one was computed from; otherwise null.
	/// </summary>
	public static SgExpression? TryRemoveCamera(SgExpression lane, int component, SgExpressionFactory factory)
	{
		if (lane.Op != SgOp.Add)
		{
			return null;
		}
		foreach (string name in CameraNames)
		{
			SgExpression camera = factory.Negate(factory.Source(new SgSource(SgSourceKind.Global, name, component)));
			int index = Array.FindIndex(lane.Children, c => ReferenceEquals(c, camera));
			if (index >= 0)
			{
				return factory.Add(lane.Children.Where((_, i) => i != index));
			}
		}
		return null;
	}
}
