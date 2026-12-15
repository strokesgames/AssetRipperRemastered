using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Decides the component count of the typed views that a kernel program only clears or loads from, with the other programs
/// of the compute shader that bind the view of the same name.
/// </summary>
/// <remarks>
/// <para>
/// A kernel that only clears a view with a constant (<c>_Result[id] = 0</c>) compiles to the same store whether the view was
/// declared with one component or four, and a kernel that only reads the first lane of a view does not show whether it has
/// more. The kernels of a <c>.compute</c> file usually share one declaration of each view, so the kernels that store
/// computed values to the view show its count, and the clearing and loading kernels take it. Without such a kernel, the
/// evidence of all kernels together decides: views that are only cleared get one component, as in shader programs.
/// </para>
/// <para>
/// Kernels that store computed values or use atomics keep the count of their own uses, because a file can declare a view
/// differently for different kernels. Views are matched by the names in Unity's binding metadata; views without a name are
/// decided from their own kernel.
/// </para>
/// </remarks>
internal static class ComputeViewComponentConsensus
{
	/// <summary>
	/// Applies the consensus to the converted programs of one compute shader.
	/// </summary>
	public static void Apply(IReadOnlyList<(UShaderProgram Program, ShaderParameters Parameters)> programs)
	{
		Dictionary<string, UsilViewComponents> shared = new(StringComparer.Ordinal);
		foreach ((UShaderProgram program, ShaderParameters parameters) in programs)
		{
			foreach (UsilResource view in program.Uavs.Values)
			{
				if (UsilTypedViews.IsTyped(view) && GetName(parameters, view.Register) is { } name)
				{
					shared[name] = UsilViewComponents.Combine(shared.GetValueOrDefault(name), view.ComponentEvidence);
				}
			}
		}
		foreach ((UShaderProgram program, ShaderParameters parameters) in programs)
		{
			foreach (UsilResource view in program.Uavs.Values.ToList())
			{
				if (!UsilTypedViews.IsTyped(view) || view.ComponentEvidence.Evidence == UsilViewComponentEvidence.Stores)
				{
					continue;
				}
				UsilViewComponents decided = GetName(parameters, view.Register) is { } name ? shared[name] : view.ComponentEvidence;
				UsilTypedViews.SetComponentCount(program, view.Register, decided.DeclaredCount);
			}
		}
	}

	private static string? GetName(ShaderParameters parameters, int register)
	{
		foreach (UavParameter uav in parameters.Uavs)
		{
			if (uav.Index == register && uav.Name.Length > 0)
			{
				return uav.Name;
			}
		}
		return null;
	}
}
