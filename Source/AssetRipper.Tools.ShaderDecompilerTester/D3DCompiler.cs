using System.Runtime.InteropServices;
using System.Text;

namespace AssetRipper.Tools.ShaderDecompilerTester;

/// <summary>
/// Compiles HLSL with the system d3dcompiler_47.dll (Windows only), the same compiler Unity uses for Direct3D 11.
/// </summary>
internal static unsafe partial class D3DCompiler
{
	/// <summary>
	/// D3DCOMPILE_ENABLE_BACKWARDS_COMPATIBILITY, which Unity passes so that DX9-style sampler syntax compiles.
	/// </summary>
	private const uint EnableBackwardsCompatibility = 1 << 12;

	private static readonly Lazy<bool> available = new(CheckAvailable);

	/// <summary>
	/// Whether the compiler can be used on this machine.
	/// </summary>
	public static bool IsAvailable => available.Value;

	/// <summary>
	/// Compiles <paramref name="source"/>.
	/// </summary>
	/// <param name="source">The HLSL source.</param>
	/// <param name="entryPoint">The entry function.</param>
	/// <param name="profile">The target profile, such as ps_5_0.</param>
	/// <param name="defines">Preprocessor symbols to define as 1.</param>
	/// <returns>Whether compilation succeeded, and the compiler messages.</returns>
	public static (bool Success, string Messages) Compile(string source, string entryPoint, string profile, IReadOnlyList<string> defines)
	{
		byte[] sourceBytes = Encoding.UTF8.GetBytes(source);
		List<nint> allocations = [];
		try
		{
			ShaderMacro* macros = stackalloc ShaderMacro[defines.Count + 1];
			for (int i = 0; i < defines.Count; i++)
			{
				nint name = Marshal.StringToCoTaskMemUTF8(defines[i]);
				nint value = Marshal.StringToCoTaskMemUTF8("1");
				allocations.Add(name);
				allocations.Add(value);
				macros[i] = new ShaderMacro(name, value);
			}
			macros[defines.Count] = default;

			nint entry = Marshal.StringToCoTaskMemUTF8(entryPoint);
			nint target = Marshal.StringToCoTaskMemUTF8(profile);
			nint sourceName = Marshal.StringToCoTaskMemUTF8("decompiled.hlsl");
			allocations.Add(entry);
			allocations.Add(target);
			allocations.Add(sourceName);

			void* code = null;
			void* errors = null;
			int result;
			fixed (byte* sourcePointer = sourceBytes)
			{
				result = D3DCompile(sourcePointer, (nuint)sourceBytes.Length, (byte*)sourceName, macros, null, (byte*)entry, (byte*)target, EnableBackwardsCompatibility, 0, &code, &errors);
			}

			string messages = errors is null ? string.Empty : StripSourcePath(ReadBlobText(errors));
			Release(code);
			Release(errors);
			return (result >= 0, messages);
		}
		finally
		{
			foreach (nint allocation in allocations)
			{
				Marshal.FreeCoTaskMem(allocation);
			}
		}
	}

	/// <summary>
	/// Removes the directory the compiler prefixes to the source name, so messages start with "decompiled.hlsl(line,column)".
	/// </summary>
	private static string StripSourcePath(string messages)
	{
		return System.Text.RegularExpressions.Regex.Replace(messages, @"^[^\r\n]*?(decompiled\.hlsl)", "$1", System.Text.RegularExpressions.RegexOptions.Multiline);
	}

	private static bool CheckAvailable()
	{
		if (!OperatingSystem.IsWindows())
		{
			return false;
		}
		try
		{
			(bool success, _) = Compile("float4 main() : SV_Target { return 1; }", "main", "ps_4_0", []);
			return success;
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
		{
			return false;
		}
	}

	private static string ReadBlobText(void* blob)
	{
		void** vtable = *(void***)blob;
		delegate* unmanaged[Stdcall]<void*, void*> getBufferPointer = (delegate* unmanaged[Stdcall]<void*, void*>)vtable[3];
		delegate* unmanaged[Stdcall]<void*, nuint> getBufferSize = (delegate* unmanaged[Stdcall]<void*, nuint>)vtable[4];
		byte* pointer = (byte*)getBufferPointer(blob);
		int size = (int)getBufferSize(blob);
		ReadOnlySpan<byte> bytes = new(pointer, size);
		int terminator = bytes.IndexOf((byte)0);
		return Encoding.UTF8.GetString(terminator >= 0 ? bytes[..terminator] : bytes);
	}

	private static void Release(void* blob)
	{
		if (blob is null)
		{
			return;
		}
		void** vtable = *(void***)blob;
		delegate* unmanaged[Stdcall]<void*, uint> release = (delegate* unmanaged[Stdcall]<void*, uint>)vtable[2];
		release(blob);
	}

	[LibraryImport("d3dcompiler_47.dll")]
	private static partial int D3DCompile(void* sourceData, nuint sourceDataSize, byte* sourceName, ShaderMacro* defines, void* include, byte* entryPoint, byte* target, uint flags1, uint flags2, void** code, void** errorMessages);

	/// <summary>
	/// D3D_SHADER_MACRO: a name and a definition, both zero-terminated UTF-8.
	/// </summary>
	[StructLayout(LayoutKind.Sequential)]
	private readonly struct ShaderMacro
	{
		public readonly nint Name;
		public readonly nint Definition;

		public ShaderMacro(nint name, nint definition)
		{
			Name = name;
			Definition = definition;
		}
	}
}
