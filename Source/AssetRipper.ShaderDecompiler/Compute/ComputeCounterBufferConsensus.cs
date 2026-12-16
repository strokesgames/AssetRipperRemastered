using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Finds the views that a kernel program turned into append or consume buffers although another program of the compute shader
/// uses the view of the same name otherwise.
/// </summary>
/// <remarks>
/// <para>
/// On Vulkan, a counter buffer does not say whether the source declared an <c>AppendStructuredBuffer</c> (or
/// <c>ConsumeStructuredBuffer</c>) or a <c>RWStructuredBuffer</c> whose <c>IncrementCounter</c> indexes the element it writes,
/// because both compile to the same instructions; <see cref="Usil.Fixers.UsilCounterBufferResolver"/> takes the append buffer when
/// the program allows it. The kernels of a <c>.compute</c> file share one declaration of each view, so a view that another
/// program reads, writes or counts directly was a <c>RWStructuredBuffer</c>, and the programs that took it as an append or
/// consume buffer are converted again with the view kept as one. So is a view that one program appends to and another consumes
/// from. Views are matched by the names in Unity's binding metadata.
/// </para>
/// <para>
/// Direct3D programs say which views are append or consume buffers in their declarations, so they never disagree.
/// </para>
/// </remarks>
internal static class ComputeCounterBufferConsensus
{
	/// <summary>
	/// The names of the views that some of <paramref name="programs"/> use as append or consume buffers while another uses them
	/// otherwise, or as the other kind.
	/// </summary>
	public static HashSet<string> FindViewsUsedOtherwise(IReadOnlyList<(UShaderProgram Program, ShaderParameters Parameters)> programs)
	{
		Dictionary<string, HashSet<UsilCounterBufferKind>> kinds = new(StringComparer.Ordinal);
		HashSet<string> direct = new(StringComparer.Ordinal);
		foreach ((UShaderProgram program, ShaderParameters parameters) in programs)
		{
			foreach (UsilResource view in program.Uavs.Values)
			{
				if (view.CounterBufferKind != UsilCounterBufferKind.None && GetName(parameters, view.Register) is { } name)
				{
					if (!kinds.TryGetValue(name, out HashSet<UsilCounterBufferKind>? set))
					{
						set = [];
						kinds.Add(name, set);
					}
					set.Add(view.CounterBufferKind);
				}
			}
			foreach (UsilInstruction instruction in program.Instructions)
			{
				// The instructions of an append or consume group name their element local.
				if (instruction.ElementLocal is not null)
				{
					continue;
				}
				foreach (UsilOperand? operand in instruction.SrcOperands.Append(instruction.DestOperand))
				{
					if (operand is { OperandType: UsilOperandType.UavRegister } && GetName(parameters, operand.RegisterIndex) is { } name)
					{
						direct.Add(name);
					}
				}
			}
		}
		HashSet<string> result = new(StringComparer.Ordinal);
		foreach ((string name, HashSet<UsilCounterBufferKind> set) in kinds)
		{
			if (set.Count > 1 || direct.Contains(name))
			{
				result.Add(name);
			}
		}
		return result;
	}

	/// <summary>
	/// Whether <paramref name="program"/> uses one of <paramref name="names"/> as an append or consume buffer.
	/// </summary>
	public static bool UsesAsCounterBuffer(UShaderProgram program, ShaderParameters parameters, IReadOnlySet<string> names)
	{
		return program.Uavs.Values.Any(v => v.CounterBufferKind != UsilCounterBufferKind.None && GetName(parameters, v.Register) is { } name && names.Contains(name));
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
