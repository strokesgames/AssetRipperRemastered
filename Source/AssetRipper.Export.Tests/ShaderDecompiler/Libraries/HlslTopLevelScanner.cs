using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Libraries;

/// <summary>
/// Finds the global declarations of preprocessed HLSL: constant buffers with their members, global variables, resources,
/// functions, structs and typedefs. Bodies of functions and structs are skipped.
/// </summary>
/// <remarks>
/// Only used to build the shader library tables from Unity's library sources; it understands the subset of HLSL that the
/// libraries use at global scope.
/// </remarks>
internal sealed class HlslTopLevelScanner
{
	private static readonly HashSet<string> Modifiers = new(["static", "const", "uniform", "extern", "volatile", "precise", "shared", "groupshared", "row_major", "column_major", "linear", "centroid", "nointerpolation", "noperspective", "sample", "globallycoherent", "inline", "unorm", "snorm", "in", "out", "inout"], StringComparer.Ordinal);

	private readonly List<string> tokens;
	private int position;

	private HlslTopLevelScanner(List<string> tokens)
	{
		this.tokens = tokens;
	}

	/// <summary>
	/// One declared variable.
	/// </summary>
	/// <param name="Type">The type, such as float4 or Texture2D&lt;float4&gt;.</param>
	/// <param name="Name">The name.</param>
	/// <param name="ArraySize">The array size text, or empty.</param>
	/// <param name="IsStatic">Whether it is static (not part of a constant buffer).</param>
	public sealed record class Variable(string Type, string Name, string ArraySize, bool IsStatic);

	/// <summary>
	/// The constant buffers with their members, in declaration order.
	/// </summary>
	public List<(string Name, List<Variable> Members)> Buffers { get; } = [];

	/// <summary>
	/// The global variables and resources outside constant buffers, in declaration order.
	/// </summary>
	public List<Variable> Globals { get; } = [];

	/// <summary>
	/// The names of functions, structs and typedefs.
	/// </summary>
	public HashSet<string> TypeAndFunctionNames { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Scans preprocessed HLSL.
	/// </summary>
	public static HlslTopLevelScanner Scan(string text)
	{
		HlslTopLevelScanner scanner = new(Tokenize(text));
		scanner.ScanAll();
		return scanner;
	}

	private void ScanAll()
	{
		while (position < tokens.Count)
		{
			string token = tokens[position];
			switch (token)
			{
				case ";":
					position++;
					break;
				case "[":
					SkipBalanced("[", "]");
					break;
				case "cbuffer" or "tbuffer":
					ScanBuffer();
					break;
				case "struct":
					position++;
					if (IsIdentifier(Peek()))
					{
						TypeAndFunctionNames.Add(tokens[position]);
						position++;
					}
					if (Peek() == "{")
					{
						SkipBalanced("{", "}");
					}
					SkipTo(";");
					break;
				case "typedef":
					{
						int end = tokens.IndexOf(";", position);
						if (end < 0)
						{
							position = tokens.Count;
							break;
						}
						TypeAndFunctionNames.Add(tokens[end - 1]);
						position = end + 1;
					}
					break;
				default:
					ScanDeclaration(Globals);
					break;
			}
		}
	}

	private void ScanBuffer()
	{
		position++;
		string name = tokens[position++];
		while (position < tokens.Count && tokens[position] != "{")
		{
			position++;
		}
		position++;
		List<Variable> members = [];
		while (position < tokens.Count && tokens[position] != "}")
		{
			ScanDeclaration(members);
		}
		position++;
		Buffers.Add((name, members));
	}

	/// <summary>
	/// Reads one declaration statement: variables, or a function definition or prototype.
	/// </summary>
	private void ScanDeclaration(List<Variable> variables)
	{
		bool isStatic = false;
		while (position < tokens.Count && Modifiers.Contains(tokens[position]))
		{
			isStatic |= tokens[position] is "static" or "groupshared";
			position++;
		}
		if (position >= tokens.Count)
		{
			return;
		}
		StringBuilder type = new(tokens[position++]);
		if (Peek() == "<")
		{
			int depth = 0;
			do
			{
				string part = tokens[position++];
				depth += part == "<" ? 1 : part == ">" ? -1 : 0;
				type.Append(part);
			}
			while (depth > 0 && position < tokens.Count);
		}
		while (position < tokens.Count)
		{
			string name = tokens[position++];
			if (Peek() == "(")
			{
				// A function: its name, parameters and body or prototype end.
				TypeAndFunctionNames.Add(name);
				SkipBalanced("(", ")");
				while (position < tokens.Count && tokens[position] is not ("{" or ";"))
				{
					position++;
				}
				if (Peek() == "{")
				{
					SkipBalanced("{", "}");
				}
				else
				{
					position++;
				}
				return;
			}
			string array = string.Empty;
			while (Peek() == "[")
			{
				int start = position;
				SkipBalanced("[", "]");
				array += string.Concat(tokens.Skip(start + 1).Take(position - start - 2));
			}
			// Semantics, registers, annotations and initializers up to the next declarator or the end.
			int depth = 0;
			while (position < tokens.Count)
			{
				string part = tokens[position];
				if (depth == 0 && part is "," or ";" or "}")
				{
					break;
				}
				depth += part is "(" or "{" or "[" ? 1 : part is ")" or "}" or "]" ? -1 : 0;
				position++;
			}
			variables.Add(new Variable(type.ToString(), name, array, isStatic));
			if (Peek() == ",")
			{
				position++;
				continue;
			}
			if (Peek() == ";")
			{
				position++;
			}
			return;
		}
	}

	private string? Peek()
	{
		return position < tokens.Count ? tokens[position] : null;
	}

	private void SkipTo(string token)
	{
		while (position < tokens.Count && tokens[position] != token)
		{
			position++;
		}
		position++;
	}

	private void SkipBalanced(string open, string close)
	{
		int depth = 0;
		do
		{
			string token = tokens[position++];
			if (token == open)
			{
				depth++;
			}
			else if (token == close)
			{
				depth--;
			}
		}
		while (depth > 0 && position < tokens.Count);
	}

	private static bool IsIdentifier(string? token)
	{
		return token is { Length: > 0 } && (char.IsAsciiLetter(token[0]) || token[0] == '_');
	}

	private static List<string> Tokenize(string text)
	{
		List<string> tokens = [];
		int i = 0;
		while (i < text.Length)
		{
			char c = text[i];
			if (char.IsWhiteSpace(c))
			{
				i++;
			}
			else if (c == '#')
			{
				// #line and #pragma lines of the preprocessed text.
				while (i < text.Length && text[i] != '\n')
				{
					i++;
				}
			}
			else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
			{
				while (i < text.Length && text[i] != '\n')
				{
					i++;
				}
			}
			else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
			{
				int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
				i = end < 0 ? text.Length : end + 2;
			}
			else if (char.IsAsciiLetter(c) || c == '_')
			{
				int start = i;
				while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_'))
				{
					i++;
				}
				tokens.Add(text[start..i]);
			}
			else if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
			{
				int start = i;
				while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '.' or '_'))
				{
					i++;
				}
				tokens.Add(text[start..i]);
			}
			else if (c == '"')
			{
				int end = text.IndexOf('"', i + 1);
				i = end < 0 ? text.Length : end + 1;
				tokens.Add("\"\"");
			}
			else
			{
				tokens.Add(c.ToString());
				i++;
			}
		}
		return tokens;
	}
}
