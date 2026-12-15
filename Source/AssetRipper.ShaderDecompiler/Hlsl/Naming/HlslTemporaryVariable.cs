namespace AssetRipper.ShaderDecompiler.Hlsl.Naming;

/// <summary>
/// One variable of a function: the values of one temporary register that are written or read together.
/// </summary>
internal sealed class HlslTemporaryVariable
{
	/// <summary>
	/// Creates a variable for values of <paramref name="register"/>.
	/// </summary>
	public HlslTemporaryVariable(int register)
	{
		Register = register;
	}

	/// <summary>
	/// The temporary register the values live in.
	/// </summary>
	public int Register { get; }

	/// <summary>
	/// The register components the variable holds, bit <c>c</c> for component <c>c</c>.
	/// </summary>
	public int Lanes { get; set; }

	/// <summary>
	/// The index of the first instruction that writes or reads the variable.
	/// </summary>
	public int FirstReference { get; set; } = int.MaxValue;

	/// <summary>
	/// The index of the last instruction that writes or reads the variable.
	/// </summary>
	public int LastReference { get; set; } = -1;

	/// <summary>
	/// The indices of the instructions that write the variable, in program order.
	/// </summary>
	public List<int> Definitions { get; } = [];

	/// <summary>
	/// Whether some of its values are kept in the float variable.
	/// </summary>
	public bool UsesFloatStorage { get; set; }

	/// <summary>
	/// Whether some of its values are kept in the uint variable (see <see cref="Usil.UsilOperand.IntegerStorage"/>).
	/// </summary>
	public bool UsesIntegerStorage { get; set; }

	/// <summary>
	/// The number of components the variable holds.
	/// </summary>
	public int Width => System.Numerics.BitOperations.PopCount((uint)Lanes);
}
