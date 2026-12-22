using System.Collections.Frozen;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Public types of the .NET class library that have the same name as a type of Unity.
/// </summary>
/// <remarks>
/// IL2CPP removes unused types from a game, so the decompiler does not know that such a name means two things in a real project. The list
/// has the types of the libraries that Unity projects refer to by default, compared with the engine assemblies of Unity 2022.3 and
/// 6000.3, uGUI, TextMesh Pro and the Input System. Attributes are not in it, because no method body names them.
/// </remarks>
internal static class StrippedNames
{
	private static readonly FrozenDictionary<string, FrozenSet<string>> Names = new Dictionary<string, FrozenSet<string>>(StringComparer.Ordinal)
	{
		["System"] = Create("Object", "Random", "Range"),
		["System.ComponentModel"] = Create("AsyncOperation", "Component"),
		["System.Data"] = Create("CommandType"),
		["System.Diagnostics"] = Create("Debug"),
		["System.Diagnostics.Tracing"] = Create("EventSource"),
		["System.Drawing"] = Create("Color"),
		["System.Globalization"] = Create("TextInfo"),
		["System.IO"] = Create("Directory", "File"),
		["System.IO.Compression"] = Create("CompressionLevel"),
		["System.Linq.Expressions"] = Create("Expression", "ExpressionType"),
		["System.Net"] = Create("Cookie"),
		["System.Net.NetworkInformation"] = Create("Ping"),
		["System.Numerics"] = Create("Matrix4x4", "Plane", "Quaternion", "Vector2", "Vector3", "Vector4"),
		["System.Reflection"] = Create("Pointer"),
		["System.Reflection.Emit"] = Create("Label"),
		["System.Threading"] = Create("ThreadPriority"),
	}.ToFrozenDictionary(StringComparer.Ordinal);

	/// <summary>
	/// Whether a namespace of the class library has a type with this name.
	/// </summary>
	public static bool Contains(string @namespace, string name)
	{
		return Names.TryGetValue(@namespace, out FrozenSet<string>? names) && names.Contains(name);
	}

	private static FrozenSet<string> Create(params string[] names)
	{
		return names.ToFrozenSet(StringComparer.Ordinal);
	}
}
