using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Hlsl.Libraries;

/// <summary>
/// What a Unity shader library declares for Direct3D 11, read from a table of <see cref="ShaderLibraryTables"/>.
/// </summary>
/// <remarks>
/// The layout text has one block per constant buffer (<c>cbuffer &lt;name&gt; &lt;size&gt;</c>, then one
/// <c>&lt;offset&gt; &lt;declaration&gt;</c> line per member; <c>$Globals</c> holds the global variables), then one
/// <c>resource &lt;type&gt; &lt;name&gt;</c> or <c>sampler &lt;type&gt; &lt;name&gt;</c> line per resource, in declaration order.
/// </remarks>
internal sealed class ShaderLibrary
{
	/// <summary>
	/// The name of the buffer that holds the global variables.
	/// </summary>
	public const string GlobalsName = "$Globals";

	/// <summary>
	/// Creates a library from its tables.
	/// </summary>
	/// <param name="include">The file a shader includes, as written in the <c>#include</c> directive.</param>
	/// <param name="layout">The layout text.</param>
	/// <param name="keywords">The keywords that change the declarations, separated by white space.</param>
	/// <param name="identifiers">The other names the library defines, separated by white space.</param>
	public ShaderLibrary(string include, string layout, string keywords, string identifiers)
	{
		Include = include;
		Keywords = Split(keywords).ToHashSet(StringComparer.Ordinal);
		Identifiers = Split(identifiers).ToHashSet(StringComparer.Ordinal);
		List<(string Name, int Size, List<ShaderLibraryMember> Members)> buffers = [];
		List<ShaderLibraryResource> resources = [];
		foreach (string rawLine in layout.Split('\n'))
		{
			string line = rawLine.Trim();
			if (line.Length == 0)
			{
				continue;
			}
			string[] parts = line.Split(' ', 3);
			if (string.Equals(parts[0], "cbuffer", StringComparison.Ordinal))
			{
				buffers.Add((parts[1], int.Parse(parts[2], CultureInfo.InvariantCulture), []));
			}
			else if (parts[0] is "resource" or "sampler")
			{
				string declaration = line[(parts[0].Length + 1)..];
				int space = declaration.LastIndexOf(' ');
				resources.Add(new ShaderLibraryResource(declaration[(space + 1)..], declaration[..space], string.Equals(parts[0], "sampler", StringComparison.Ordinal)));
			}
			else if (buffers.Count > 0)
			{
				string declaration = line[(parts[0].Length + 1)..];
				buffers[^1].Members.Add(new ShaderLibraryMember(ShaderMemberDeclaration.Parse(declaration).Name, int.Parse(parts[0], CultureInfo.InvariantCulture), declaration));
			}
		}
		List<ShaderLibraryBuffer> all = buffers.Select(b => new ShaderLibraryBuffer(b.Name, b.Size, b.Members)).ToList();
		Globals = all.FirstOrDefault(b => string.Equals(b.Name, GlobalsName, StringComparison.Ordinal)) ?? new ShaderLibraryBuffer(GlobalsName, 0, []);
		Buffers = all.Where(b => !string.Equals(b.Name, GlobalsName, StringComparison.Ordinal)).ToList();
		Resources = resources;
		Names = new HashSet<string>(Globals.Members.Select(m => m.Name)
			.Concat(Buffers.Select(b => b.Name))
			.Concat(Buffers.SelectMany(b => b.Members).Select(m => m.Name))
			.Concat(Resources.Select(r => r.Name)), StringComparer.Ordinal);
	}

	/// <summary>
	/// The file a shader includes, such as <c>Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl</c>.
	/// </summary>
	public string Include { get; }

	/// <summary>
	/// The global variables, in <c>$Globals</c> at the offsets the compiler gives them. Its size is where the globals of
	/// code after the include start.
	/// </summary>
	public ShaderLibraryBuffer Globals { get; }

	/// <summary>
	/// The constant buffers in declaration order.
	/// </summary>
	public IReadOnlyList<ShaderLibraryBuffer> Buffers { get; }

	/// <summary>
	/// The textures, buffers and samplers in declaration order.
	/// </summary>
	public IReadOnlyList<ShaderLibraryResource> Resources { get; }

	/// <summary>
	/// The keywords that change what the library declares.
	/// </summary>
	public IReadOnlySet<string> Keywords { get; }

	/// <summary>
	/// The names the library defines besides its variables and resources: functions, types, static constants and macros.
	/// </summary>
	public IReadOnlySet<string> Identifiers { get; }

	/// <summary>
	/// The names of the library's variables, constant buffers and resources.
	/// </summary>
	public IReadOnlySet<string> Names { get; }

	private static IEnumerable<string> Split(string text)
	{
		return text.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
	}
}

/// <summary>
/// A constant buffer a library declares.
/// </summary>
/// <param name="Name">The buffer name.</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="Members">The members in offset order.</param>
internal sealed record class ShaderLibraryBuffer(string Name, int Size, IReadOnlyList<ShaderLibraryMember> Members)
{
	/// <summary>
	/// The member named <paramref name="name"/>, or null.
	/// </summary>
	public ShaderLibraryMember? Find(string name)
	{
		return Members.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.Ordinal));
	}
}

/// <summary>
/// A member of a library's constant buffer.
/// </summary>
/// <param name="Name">The name.</param>
/// <param name="Offset">The byte offset.</param>
/// <param name="Declaration">The declaration, such as <c>float4 unity_LightIndices[2]</c>.</param>
internal sealed record class ShaderLibraryMember(string Name, int Offset, string Declaration);

/// <summary>
/// A texture, buffer or sampler a library declares.
/// </summary>
/// <param name="Name">The name.</param>
/// <param name="Type">The HLSL type, such as <c>TextureCube</c>.</param>
/// <param name="IsSampler">Whether it is a sampler.</param>
internal sealed record class ShaderLibraryResource(string Name, string Type, bool IsSampler);
