using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Validation;

/// <summary>
/// Compiling and preprocessing with <c>#include</c> support.
/// </summary>
/// <remarks>
/// The compiler asks an <c>ID3DInclude</c> for every included file. This one passes the include name and the path of the
/// including file (null for the main source) to a resolver, which returns the full path of the file to read, or null when
/// it is not found. Nested includes then resolve relative paths against the file they are in.
/// </remarks>
public static unsafe partial class D3DShaderCompiler
{
	/// <summary>
	/// Resolves an <c>#include</c>.
	/// </summary>
	/// <param name="name">The name in the directive, such as <c>Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl</c>.</param>
	/// <param name="parentPath">The full path of the including file, or null for the main source.</param>
	/// <returns>The full path of the file, or null when it is not found.</returns>
	public delegate string? IncludeResolver(string name, string? parentPath);

	/// <summary>
	/// Compiles <paramref name="source"/>, resolving its includes with <paramref name="resolver"/>.
	/// </summary>
	/// <param name="source">The HLSL source.</param>
	/// <param name="entryPoint">The entry function.</param>
	/// <param name="profile">The target profile, such as ps_5_0.</param>
	/// <param name="defines">Preprocessor symbols and their values.</param>
	/// <param name="resolver">The include resolver.</param>
	/// <param name="flags">The D3DCOMPILE flags.</param>
	public static D3DCompileResult Compile(string source, string entryPoint, string profile, IReadOnlyList<KeyValuePair<string, string>> defines, IncludeResolver resolver, uint flags = EnableBackwardsCompatibility)
	{
		return Run(source, defines, resolver, (sourcePointer, length, sourceName, macros, include) =>
		{
			nint entry = Marshal.StringToCoTaskMemUTF8(entryPoint);
			nint target = Marshal.StringToCoTaskMemUTF8(profile);
			try
			{
				void* code = null;
				void* errors = null;
				int result = D3DCompile(sourcePointer, length, sourceName, macros, include, (byte*)entry, (byte*)target, flags, 0, &code, &errors);
				string messages = errors is null ? string.Empty : StripSourcePath(Encoding.UTF8.GetString(TrimTerminator(ReadBlob(errors))));
				byte[] bytecode = code is null ? [] : ReadBlob(code).ToArray();
				Release(code);
				Release(errors);
				return new D3DCompileResult(result >= 0, messages, bytecode);
			}
			finally
			{
				Marshal.FreeCoTaskMem(entry);
				Marshal.FreeCoTaskMem(target);
			}
		});
	}

	/// <summary>
	/// Preprocesses <paramref name="source"/>, resolving its includes with <paramref name="resolver"/>.
	/// </summary>
	/// <returns>The result, with the preprocessed text as UTF-8 in <see cref="D3DCompileResult.Bytecode"/>.</returns>
	public static D3DCompileResult Preprocess(string source, IReadOnlyList<KeyValuePair<string, string>> defines, IncludeResolver resolver)
	{
		return Run(source, defines, resolver, (sourcePointer, length, sourceName, macros, include) =>
		{
			void* text = null;
			void* errors = null;
			int result = D3DPreprocess(sourcePointer, length, sourceName, macros, include, &text, &errors);
			string messages = errors is null ? string.Empty : StripSourcePath(Encoding.UTF8.GetString(TrimTerminator(ReadBlob(errors))));
			byte[] output = text is null ? [] : TrimTerminator(ReadBlob(text)).ToArray();
			Release(text);
			Release(errors);
			return new D3DCompileResult(result >= 0, messages, output);
		});
	}

	private delegate D3DCompileResult Invocation(byte* source, nuint length, byte* sourceName, ShaderMacro* macros, void* include);

	private static D3DCompileResult Run(string source, IReadOnlyList<KeyValuePair<string, string>> defines, IncludeResolver resolver, Invocation invocation)
	{
		byte[] sourceBytes = Encoding.UTF8.GetBytes(source);
		List<nint> allocations = [];
		IncludeHandler handler = new(resolver);
		GCHandle handle = GCHandle.Alloc(handler);
		IncludeObject* include = (IncludeObject*)NativeMemory.Alloc((nuint)sizeof(IncludeObject));
		try
		{
			include->VTable = IncludeVTable.Pointer;
			include->Handler = GCHandle.ToIntPtr(handle);
			ShaderMacro* macros = stackalloc ShaderMacro[defines.Count + 1];
			for (int i = 0; i < defines.Count; i++)
			{
				nint name = Marshal.StringToCoTaskMemUTF8(defines[i].Key);
				nint value = Marshal.StringToCoTaskMemUTF8(defines[i].Value);
				allocations.Add(name);
				allocations.Add(value);
				macros[i] = new ShaderMacro(name, value);
			}
			macros[defines.Count] = default;
			nint sourceName = Marshal.StringToCoTaskMemUTF8(SourceName);
			allocations.Add(sourceName);
			fixed (byte* sourcePointer = sourceBytes)
			{
				return invocation(sourcePointer, (nuint)sourceBytes.Length, (byte*)sourceName, macros, include);
			}
		}
		finally
		{
			NativeMemory.Free(include);
			handle.Free();
			handler.FreeAll();
			foreach (nint allocation in allocations)
			{
				Marshal.FreeCoTaskMem(allocation);
			}
		}
	}

	/// <summary>
	/// Rewrites what Unity's own preprocessor accepts and FXC's does not: function-like macros without parameters
	/// (<c>#define PopMarker()</c>), which FXC can neither define nor invoke. Each gets one unused parameter, and the
	/// invocations of the ones found so far (<paramref name="macros"/>, which this adds to) pass it a 0.
	/// </summary>
	internal static string MakeFxcCompatible(string text, HashSet<string> macros)
	{
		foreach (Match match in EmptyParameterMacro().Matches(text))
		{
			macros.Add(match.Groups[2].Value);
		}
		text = EmptyParameterMacro().Replace(text, "$1$2(unused_parameter)");
		foreach (string macro in macros)
		{
			text = Regex.Replace(text, $@"\b{macro}\s*\(\s*\)", $"{macro}(0)");
		}
		return text;
	}

	[GeneratedRegex(@"^(\s*#\s*define\s+)([A-Za-z_][A-Za-z0-9_]*)\(\s*\)", RegexOptions.Multiline)]
	private static partial Regex EmptyParameterMacro();

	[LibraryImport("d3dcompiler_47.dll")]
	private static partial int D3DPreprocess(void* sourceData, nuint sourceDataSize, byte* sourceName, ShaderMacro* defines, void* include, void** codeText, void** errorMessages);

	/// <summary>
	/// The native object the compiler calls: a pointer to the method table, followed by the handle of the managed handler.
	/// </summary>
	[StructLayout(LayoutKind.Sequential)]
	private struct IncludeObject
	{
		public void** VTable;
		public nint Handler;
	}

	/// <summary>
	/// The method table of <c>ID3DInclude</c>: Open and Close, without IUnknown.
	/// </summary>
	private static class IncludeVTable
	{
		public static readonly void** Pointer = Create();

		private static void** Create()
		{
			void** table = (void**)NativeMemory.Alloc((nuint)(2 * sizeof(void*)));
			table[0] = (delegate* unmanaged<IncludeObject*, int, byte*, void*, void**, uint*, int>)&Open;
			table[1] = (delegate* unmanaged<IncludeObject*, void*, int>)&Close;
			return table;
		}
	}

	[UnmanagedCallersOnly]
	private static int Open(IncludeObject* self, int includeType, byte* fileName, void* parentData, void** data, uint* bytes)
	{
		try
		{
			IncludeHandler handler = (IncludeHandler)GCHandle.FromIntPtr(self->Handler).Target!;
			string name = Marshal.PtrToStringUTF8((nint)fileName) ?? string.Empty;
			return handler.Open(name, parentData, data, bytes) ? 0 : unchecked((int)0x80004005);
		}
		catch (Exception)
		{
			return unchecked((int)0x80004005);
		}
	}

	[UnmanagedCallersOnly]
	private static int Close(IncludeObject* self, void* data)
	{
		return 0;
	}

	/// <summary>
	/// Reads the files the resolver names and keeps them in native memory until the compiler is done.
	/// </summary>
	private sealed class IncludeHandler(IncludeResolver resolver)
	{
		private readonly Dictionary<nint, string> paths = [];
		private readonly List<nint> buffers = [];
		private readonly HashSet<string> macros = new(StringComparer.Ordinal);

		public bool Open(string name, void* parentData, void** data, uint* bytes)
		{
			string? parentPath = parentData is null ? null : paths.GetValueOrDefault((nint)parentData);
			string? path = resolver(name.Replace('\\', '/'), parentPath);
			if (path is null || !File.Exists(path))
			{
				return false;
			}
			byte[] content = Encoding.UTF8.GetBytes(MakeFxcCompatible(File.ReadAllText(path), macros));
			nint buffer = (nint)NativeMemory.Alloc((nuint)Math.Max(content.Length, 1));
			Marshal.Copy(content, 0, buffer, content.Length);
			buffers.Add(buffer);
			paths[buffer] = path;
			*data = (void*)buffer;
			*bytes = (uint)content.Length;
			return true;
		}

		public void FreeAll()
		{
			foreach (nint buffer in buffers)
			{
				NativeMemory.Free((void*)buffer);
			}
			buffers.Clear();
			paths.Clear();
		}
	}
}
