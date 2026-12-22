using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// What the C++ code that IL2CPP generated does besides computing: null checks, class initializations, allocations and barriers.
/// </summary>
/// <remarks>
/// The code has no managed names, only names made from them, so a method is found only if its name is unique in the assembly.
/// </remarks>
internal sealed partial class GeneratedCode
{
	public const string NullCheck = "null check";
	public const string Barrier = "barrier";
	private readonly Dictionary<string, List<ImmutableArray<string>>> functions = new(StringComparer.Ordinal);

	/// <param name="folder">The folder with the C++ files.</param>
	public GeneratedCode(string folder)
	{
		foreach (string file in Directory.GetFiles(folder, "*.cpp"))
		{
			string assembly = FileNumber().Replace(Path.GetFileNameWithoutExtension(file), "");
			if (!assembly.StartsWith("Generic", StringComparison.Ordinal))
			{
				Read(assembly, file);
			}
		}
	}

	/// <summary>
	/// The number of functions.
	/// </summary>
	public int Count => functions.Values.Sum(f => f.Count);

	/// <summary>
	/// What a method does, in order, or null if its name does not name exactly one function.
	/// </summary>
	public ImmutableArray<string>? Find(string assembly, string type, string method)
	{
		return functions.TryGetValue($"{assembly}|{Mangle(type)}_{Mangle(method)}", out List<ImmutableArray<string>>? found) && found.Count == 1 ? found[0] : null;
	}

	/// <summary>
	/// The name for running the static constructor of a class.
	/// </summary>
	public static string Initialize(string type)
	{
		return $"initialize {Mangle(type)}";
	}

	/// <summary>
	/// The name for creating an object.
	/// </summary>
	public static string Allocate(string type)
	{
		return $"allocate {Mangle(type)}";
	}

	private void Read(string assembly, string file)
	{
		string? name = null;
		StringBuilder body = new();
		foreach (string line in File.ReadLines(file))
		{
			if (name is null)
			{
				Match match = Header().Match(line);
				if (match.Success && !line.TrimEnd().EndsWith(';'))
				{
					name = $"{assembly}|{match.Groups[1].Value}";
					body.Clear();
				}
				continue;
			}
			body.Append(line).Append('\n');
			if (line == "}")
			{
				if (!functions.TryGetValue(name, out List<ImmutableArray<string>>? found))
				{
					functions.Add(name, found = []);
				}
				found.Add([.. Step().Matches(body.ToString()).Select(Name)]);
				name = null;
			}
		}
	}

	private static string Name(Match match)
	{
		if (match.Groups["initialized"].Success)
		{
			return $"initialize {match.Groups["initialized"].Value}";
		}
		if (match.Groups["known"].Success)
		{
			// Since Unity 6.3 the types that the runtime itself uses have a name of their own.
			string known = match.Groups["known"].Value;
			return known == "systemtype" ? "initialize Type" : $"initialize {char.ToUpperInvariant(known[0])}{known[1..]}";
		}
		return match.Groups["allocated"].Success ? $"allocate {match.Groups["allocated"].Value.Replace("RuntimeObject", "Object", StringComparison.Ordinal)}"
			: match.Value.StartsWith("NullCheck", StringComparison.Ordinal) ? NullCheck
			: Barrier;
	}

	/// <summary>
	/// The name that IL2CPP gives to a type or method.
	/// </summary>
	private static string Mangle(string name)
	{
		StringBuilder result = new();
		foreach (char c in name)
		{
			if (char.IsAsciiLetterOrDigit(c) || c == '_')
			{
				result.Append(c);
			}
			else if (c is '.' or '`')
			{
				result.Append('_');
			}
			else
			{
				result.Append('U').Append(((int)c).ToString("X2"));
			}
		}
		return result.ToString();
	}

	[GeneratedRegex("__\\d+$")]
	private static partial Regex FileNumber();

	[GeneratedRegex(@"^(?:IL2CPP_EXTERN_C |IL2CPP_NO_INLINE |IL2CPP_MANAGED_FORCE_INLINE |inline )*IL2CPP_METHOD_ATTR .*?\b(\w+)_m[0-9A-F]{40}(?:_inline)? \(")]
	private static partial Regex Header();

	[GeneratedRegex(@"\bNullCheck\(|\bil2cpp_codegen_memory_barrier\(|\bil2cpp_codegen_object_new\((?:.*?&)?(?<allocated>\w+?)(?:_t(?:[0-9A-F]{40})?)?_il2cpp_TypeInfo_var|(?:\bil2cpp_codegen_runtime_class_init_inline|\bIL2CPP_RUNTIME_CLASS_INIT)\((?:il2cpp_defaults\.(?<known>\w+)_class|(?:.*?&)?(?<initialized>\w+?)_t(?:[0-9A-F]{40})?_il2cpp_TypeInfo_var)")]
	private static partial Regex Step();
}
