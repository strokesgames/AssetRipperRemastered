namespace AssetRipper.ShaderDecompiler.Validation;

/// <summary>
/// Resolves the includes of Unity shader sources to files of a Unity installation and a package cache, the way the editor does.
/// </summary>
/// <remarks>
/// <c>Packages/&lt;name&gt;/...</c> resolves to the folder of that package in one of the package folders, which may be named
/// <c>&lt;name&gt;</c> or, as in a project's <c>Library/PackageCache</c>, <c>&lt;name&gt;@&lt;hash&gt;</c>. Other names resolve
/// relative to the including file first and then to the editor's <c>CGIncludes</c> folder. It reads nothing but the
/// folders it is given; the test tool and the tests use it to compile decompiled shaders that include Unity's libraries.
/// </remarks>
public sealed class UnityIncludeResolver
{
	private const string PackagesPrefix = "Packages/";

	private readonly IReadOnlyList<string> packageFolders;
	private readonly string? cgIncludes;
	private readonly Dictionary<string, string?> packages = new(StringComparer.Ordinal);
	private readonly Lock packagesLock = new();

	/// <summary>
	/// Creates a resolver.
	/// </summary>
	/// <param name="packageFolders">Folders that hold package folders, such as a project's <c>Library/PackageCache</c>.</param>
	/// <param name="cgIncludes">The editor's <c>CGIncludes</c> folder, or null.</param>
	public UnityIncludeResolver(IReadOnlyList<string> packageFolders, string? cgIncludes)
	{
		this.packageFolders = packageFolders;
		this.cgIncludes = cgIncludes;
	}

	/// <summary>
	/// The full path of an include, or null when it is not found. Matches <see cref="D3DShaderCompiler.IncludeResolver"/>.
	/// </summary>
	public string? Resolve(string name, string? parentPath)
	{
		if (name.StartsWith(PackagesPrefix, StringComparison.Ordinal))
		{
			int slash = name.IndexOf('/', PackagesPrefix.Length);
			if (slash < 0)
			{
				return null;
			}
			string? folder = FindPackage(name[PackagesPrefix.Length..slash]);
			return folder is null ? null : Existing(Path.Combine(folder, name[(slash + 1)..]));
		}
		if (parentPath is not null && Path.GetDirectoryName(parentPath) is { } directory && Existing(Path.Combine(directory, name)) is { } relative)
		{
			return relative;
		}
		return cgIncludes is null ? null : Existing(Path.Combine(cgIncludes, name));
	}

	/// <summary>
	/// The folder of a package, or null when no package folder has it.
	/// </summary>
	public string? FindPackage(string package)
	{
		lock (packagesLock)
		{
			if (packages.TryGetValue(package, out string? cached))
			{
				return cached;
			}
			string? found = null;
			foreach (string root in packageFolders)
			{
				if (!Directory.Exists(root))
				{
					continue;
				}
				string exact = Path.Combine(root, package);
				if (Directory.Exists(exact))
				{
					found = exact;
					break;
				}
				found = Directory.EnumerateDirectories(root, $"{package}@*").Order(StringComparer.Ordinal).FirstOrDefault();
				if (found is not null)
				{
					break;
				}
			}
			packages.Add(package, found);
			return found;
		}
	}

	/// <summary>
	/// The defines Unity sets when it compiles a program for Direct3D 11 with FXC, which its libraries test, for the
	/// stage of <paramref name="profile"/> (such as ps_5_0), followed by <paramref name="keywords"/>.
	/// </summary>
	public static List<KeyValuePair<string, string>> GetDirect3D11Defines(string profile, IEnumerable<string> keywords)
	{
		string stage = profile.Length >= 2 ? profile[..2] : string.Empty;
		List<KeyValuePair<string, string>> defines =
		[
			new("SHADER_API_D3D11", "1"),
			new("SHADER_API_DESKTOP", "1"),
			new(stage switch
			{
				"vs" => "SHADER_STAGE_VERTEX",
				"gs" => "SHADER_STAGE_GEOMETRY",
				"hs" => "SHADER_STAGE_HULL",
				"ds" => "SHADER_STAGE_DOMAIN",
				"cs" => "SHADER_STAGE_COMPUTE",
				_ => "SHADER_STAGE_FRAGMENT",
			}, "1"),
			new("SHADER_TARGET", "45"),
			new("UNITY_VERSION", "600000"),
		];
		defines.AddRange(keywords.Select(k => new KeyValuePair<string, string>(k, "1")));
		return defines;
	}

	private static string? Existing(string path)
	{
		string full = Path.GetFullPath(path);
		return File.Exists(full) ? full : null;
	}
}
