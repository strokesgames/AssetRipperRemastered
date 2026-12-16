using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Gives the read-only textures and buffers of a kernel translated to text the t# registers of the Direct3D program.
/// </summary>
/// <remarks>
/// <para>
/// Unity's Metal and OpenGL compilers bind a kernel's views at the slot of their u# register and number the textures and
/// buffers after them in the order of their t# registers, textures and buffers each in their own space. So the order of the
/// binding indices Unity records gives the t# registers: textures first, then buffers, which is exact when a kernel has only
/// one of the two kinds.
/// </para>
/// <para>
/// The compiler numbers registers in declaration order, so declarations written once for every kernel would come before a
/// kernel's own and take the first registers. An explicit register keeps each kernel's order; a resource whose register
/// differs between kernels is then declared in each of them.
/// </para>
/// </remarks>
internal static class ComputeTextRegisters
{
	/// <summary>
	/// The t# register of each read-only texture and buffer by name, from the binding indices Unity records for them.
	/// </summary>
	/// <param name="textures">The textures and their binding indices.</param>
	/// <param name="buffers">The read-only buffers and their binding indices.</param>
	public static Dictionary<string, int> RankShaderResources(IEnumerable<(string Name, int Index)> textures, IEnumerable<(string Name, int Index)> buffers)
	{
		Dictionary<string, int> registers = new(StringComparer.Ordinal);
		foreach ((string name, int _) in textures.OrderBy(t => t.Index).Concat(buffers.OrderBy(b => b.Index)))
		{
			registers.TryAdd(name, registers.Count);
		}
		return registers;
	}

	/// <summary>
	/// Adds the t# register to the declarations of <paramref name="registers"/> that have no register.
	/// </summary>
	public static List<ComputeTextDeclaration> Apply(IEnumerable<ComputeTextDeclaration> declarations, IReadOnlyDictionary<string, int> registers)
	{
		List<ComputeTextDeclaration> result = [];
		foreach (ComputeTextDeclaration declaration in declarations)
		{
			if (declaration.Kind == ComputeTextDeclarationKind.Resource && registers.TryGetValue(declaration.Name, out int register)
				&& !declaration.Text.Contains('\n', StringComparison.Ordinal) && !declaration.Text.Contains("register(", StringComparison.Ordinal)
				&& declaration.Text.EndsWith($" {declaration.Name};", StringComparison.Ordinal))
			{
				string text = string.Create(CultureInfo.InvariantCulture, $"{declaration.Text[..^1]} : register(t{register});");
				result.Add(declaration with { Text = text });
			}
			else
			{
				result.Add(declaration);
			}
		}
		return result;
	}
}
