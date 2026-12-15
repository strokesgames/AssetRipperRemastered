using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Validation;

/// <summary>
/// Compiles HLSL with the system d3dcompiler_47.dll, the compiler Unity uses for Direct3D 11.
/// </summary>
/// <remarks>
/// Only available on Windows; <see cref="IsAvailable"/> is false elsewhere. It checks decompiled output without Unity
/// and produces DXBC from known HLSL for tests.
/// </remarks>
public static unsafe partial class D3DShaderCompiler
{
	/// <summary>
	/// D3DCOMPILE_ENABLE_BACKWARDS_COMPATIBILITY, which Unity passes so that DX9-style sampler syntax compiles.
	/// </summary>
	public const uint EnableBackwardsCompatibility = 1 << 12;

	/// <summary>
	/// The name the source is compiled under; messages start with it.
	/// </summary>
	public const string SourceName = "decompiled.hlsl";

	private static readonly Lazy<bool> Availability = new(CheckAvailable);

	/// <summary>
	/// Whether the compiler can be used on this machine.
	/// </summary>
	public static bool IsAvailable => Availability.Value;

	/// <summary>
	/// Compiles <paramref name="source"/>.
	/// </summary>
	/// <param name="source">The HLSL source.</param>
	/// <param name="entryPoint">The entry function.</param>
	/// <param name="profile">The target profile, such as ps_5_0.</param>
	/// <param name="defines">Preprocessor symbols to define as 1.</param>
	/// <param name="flags">The D3DCOMPILE flags.</param>
	public static D3DCompileResult Compile(string source, string entryPoint, string profile, IReadOnlyList<string> defines, uint flags = EnableBackwardsCompatibility)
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
			nint sourceName = Marshal.StringToCoTaskMemUTF8(SourceName);
			allocations.Add(entry);
			allocations.Add(target);
			allocations.Add(sourceName);

			void* code = null;
			void* errors = null;
			int result;
			fixed (byte* sourcePointer = sourceBytes)
			{
				result = D3DCompile(sourcePointer, (nuint)sourceBytes.Length, (byte*)sourceName, macros, null, (byte*)entry, (byte*)target, flags, 0, &code, &errors);
			}

			string messages = errors is null ? string.Empty : StripSourcePath(Encoding.UTF8.GetString(TrimTerminator(ReadBlob(errors))));
			byte[] bytecode = code is null ? [] : ReadBlob(code).ToArray();
			Release(code);
			Release(errors);
			return new D3DCompileResult(result >= 0, messages, bytecode);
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
		return Regex.Replace(messages, @"^[^\r\n]*?(decompiled\.hlsl)", "$1", RegexOptions.Multiline);
	}

	private static bool CheckAvailable()
	{
		if (!OperatingSystem.IsWindows())
		{
			return false;
		}
		try
		{
			return Compile("float4 main() : SV_Target { return 1; }", "main", "ps_4_0", []).Success;
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
		{
			return false;
		}
	}

	private static ReadOnlySpan<byte> ReadBlob(void* blob)
	{
		void** vtable = *(void***)blob;
		delegate* unmanaged[Stdcall]<void*, void*> getBufferPointer = (delegate* unmanaged[Stdcall]<void*, void*>)vtable[3];
		delegate* unmanaged[Stdcall]<void*, nuint> getBufferSize = (delegate* unmanaged[Stdcall]<void*, nuint>)vtable[4];
		return new ReadOnlySpan<byte>(getBufferPointer(blob), checked((int)getBufferSize(blob)));
	}

	private static ReadOnlySpan<byte> TrimTerminator(ReadOnlySpan<byte> bytes)
	{
		int terminator = bytes.IndexOf((byte)0);
		return terminator >= 0 ? bytes[..terminator] : bytes;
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
