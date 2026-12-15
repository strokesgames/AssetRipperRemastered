using System.Text;

namespace AssetRipper.ShaderDecompiler.Vulkan;

/// <summary>
/// One SPIR-V instruction: a view of its words in the module.
/// </summary>
internal sealed class SpirvInstruction
{
	private readonly uint[] words;
	private readonly int start;

	/// <summary>
	/// Creates a view of the instruction that starts at <paramref name="start"/>.
	/// </summary>
	public SpirvInstruction(uint[] words, int start, int wordCount)
	{
		this.words = words;
		this.start = start;
		WordCount = wordCount;
		Op = (SpirvOp)(words[start] & 0xFFFF);
	}

	/// <summary>
	/// The opcode.
	/// </summary>
	public SpirvOp Op { get; }

	/// <summary>
	/// The number of words, including the opcode word.
	/// </summary>
	public int WordCount { get; }

	/// <summary>
	/// The number of operand words after the opcode word.
	/// </summary>
	public int OperandCount => WordCount - 1;

	/// <summary>
	/// The word offset of the instruction in the module.
	/// </summary>
	public int Offset => start;

	/// <summary>
	/// Operand word <paramref name="index"/>, counted after the opcode word.
	/// </summary>
	/// <exception cref="SpirvException">The instruction has no such operand.</exception>
	public uint this[int index]
	{
		get
		{
			if (index < 0 || index >= OperandCount)
			{
				throw new SpirvException($"{Op} at word {start} has no operand {index}.");
			}
			return words[start + 1 + index];
		}
	}

	/// <summary>
	/// The operand words from <paramref name="first"/> to the end.
	/// </summary>
	public ReadOnlySpan<uint> GetOperands(int first)
	{
		return first >= OperandCount ? [] : words.AsSpan(start + 1 + first, OperandCount - first);
	}

	/// <summary>
	/// Reads a null-terminated UTF-8 literal string that starts at operand <paramref name="first"/>.
	/// </summary>
	/// <param name="first">The first operand word of the string.</param>
	/// <param name="wordsUsed">The number of words the string occupies, including its terminator.</param>
	public string ReadString(int first, out int wordsUsed)
	{
		List<byte> bytes = [];
		wordsUsed = 0;
		for (int i = first; i < OperandCount; i++)
		{
			uint word = this[i];
			wordsUsed++;
			for (int b = 0; b < 4; b++)
			{
				byte value = unchecked((byte)(word >> (8 * b)));
				if (value == 0)
				{
					return Encoding.UTF8.GetString(bytes.ToArray());
				}
				bytes.Add(value);
			}
		}
		return Encoding.UTF8.GetString(bytes.ToArray());
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		StringBuilder builder = new();
		builder.Append(Op.ToString());
		for (int i = 0; i < OperandCount; i++)
		{
			builder.Append(' ').Append(this[i]);
		}
		return builder.ToString();
	}
}
