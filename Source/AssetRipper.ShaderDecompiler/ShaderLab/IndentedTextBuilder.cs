using System.Text;

namespace AssetRipper.ShaderDecompiler.ShaderLab;

/// <summary>
/// Builds text line by line with tab indentation and LF line endings.
/// </summary>
internal sealed class IndentedTextBuilder
{
	private readonly StringBuilder builder = new();

	/// <summary>
	/// The current indentation depth.
	/// </summary>
	public int Indent { get; set; }

	/// <summary>
	/// Appends an indented line.
	/// </summary>
	public void AppendLine(string line)
	{
		if (line.Length > 0)
		{
			builder.Append('\t', Indent);
			builder.Append(line);
		}
		builder.Append('\n');
	}

	/// <summary>
	/// Appends text that already carries its own indentation and line endings.
	/// </summary>
	public void AppendRaw(string text)
	{
		builder.Append(text);
	}

	/// <summary>
	/// Appends an indented line and increases the indentation.
	/// </summary>
	public void OpenBlock(string line)
	{
		AppendLine(line);
		Indent++;
	}

	/// <summary>
	/// Decreases the indentation and appends a closing brace.
	/// </summary>
	public void CloseBlock()
	{
		Indent--;
		AppendLine("}");
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return builder.ToString();
	}
}
