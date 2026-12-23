using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Text;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Gives <c>extern</c> methods back which function of which native library they call.
/// </summary>
/// <remarks>
/// The metadata of IL2CPP only says that such a method exists. What was in its <c>[DllImport]</c> is in the machine code, because the
/// runtime needs it to find the function. Without it, a recovered script compiles but can never call the library.
/// </remarks>
internal static class LibraryImports
{
	private const int MaximumNameLength = 512;

	/// <summary>
	/// The values of <c>Il2CppCallConvention</c>.
	/// </summary>
	private static readonly ImplementationMapAttributes[] CallingConventions =
	[
		ImplementationMapAttributes.CallConvWinapi,
		ImplementationMapAttributes.CallConvCdecl,
		ImplementationMapAttributes.CallConvStdcall,
		ImplementationMapAttributes.CallConvThiscall,
		ImplementationMapAttributes.CallConvFastcall,
	];

	/// <summary>
	/// The values of <c>Il2CppCharSet</c>.
	/// </summary>
	private static readonly ImplementationMapAttributes[] CharacterSets =
	[
		ImplementationMapAttributes.CharSetAnsi,
		ImplementationMapAttributes.CharSetUnicode,
		ImplementationMapAttributes.CharSetNotSpec,
	];

	/// <summary>
	/// Completes all methods whose function is known.
	/// </summary>
	/// <param name="image">The binary with the names.</param>
	/// <param name="functions">What the methods look up.</param>
	/// <returns>The number of methods that were completed.</returns>
	public static int Restore(INativeImage image, IEnumerable<LibraryFunction> functions)
	{
		int count = 0;
		foreach (LibraryFunction function in functions)
		{
			MethodDefinition method = function.Method.Definition;
			if (method.ImplementationMap is null && method.DeclaringModule is { } module
				&& ReadName(image, function.Request[0], function.Request[1], image.Platform is NativePlatform.Windows ? Encoding.Unicode : Encoding.UTF8) is { } library
				&& ReadName(image, function.Request[2], function.Request[3], Encoding.UTF8) is { } name
				&& FindAttributes(function) is { } attributes)
			{
				method.ImplementationMap = new ImplementationMap(GetLibrary(module, library), name, attributes);
				count++;
			}
		}
		return count;
	}

	private static ModuleReference GetLibrary(ModuleDefinition module, string name)
	{
		foreach (ModuleReference known in module.ModuleReferences)
		{
			if (known.Name == name)
			{
				return known;
			}
		}
		ModuleReference library = new(name);
		module.ModuleReferences.Add(library);
		return library;
	}

	private static ImplementationMapAttributes? FindAttributes(LibraryFunction function)
	{
		(ulong convention, ulong characterSet, bool isExact) = (function.Request[4], function.Request[5], function.Request[7] != 0);
		return convention < (ulong)CallingConventions.Length && characterSet < (ulong)CharacterSets.Length
			? CallingConventions[convention] | CharacterSets[characterSet] | (isExact ? ImplementationMapAttributes.NoMangle : 0)
			: null;
	}

	/// <summary>
	/// Reads a name with a known number of characters, or returns null if there is anything else.
	/// </summary>
	private static string? ReadName(INativeImage image, ulong address, ulong length, Encoding encoding)
	{
		if (length is 0 or > MaximumNameLength)
		{
			return null;
		}
		byte[] bytes = new byte[(int)length * encoding.GetByteCount("a")];
		if (!image.IsReadOnly(address, bytes.Length) || !image.TryRead(address, bytes))
		{
			return null;
		}
		string name = encoding.GetString(bytes);
		return name.All(c => !char.IsControl(c) && c != '\uFFFD') ? name : null;
	}
}
