using System.Runtime.InteropServices;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Compiles HLSL to DXIL and disassembles DXIL with a DirectX Shader Compiler (dxcompiler.dll) found on the machine, for
/// tests only.
/// </summary>
/// <remarks>
/// <para>
/// The compiler is not shipped. It is looked for in the folder named by the <c>ASSETRIPPER_DXC_PATH</c> environment
/// variable, then in the Unity editors installed by Unity Hub (each editor ships the DXC it compiles with) and in the
/// Windows SDK. When none is found, <see cref="IsAvailable"/> is false and the tests that need it skip.
/// </para>
/// <para>
/// The COM interfaces are called through their vtables: IDxcCompiler3 (Compile, Disassemble), IDxcResult (GetStatus,
/// GetResult, GetErrorBuffer) and IDxcBlob (GetBufferPointer, GetBufferSize).
/// </para>
/// </remarks>
internal static class DxcCompiler
{
	/// <summary>
	/// The skip reason of the tests that need the compiler.
	/// </summary>
	public const string Requirement = "Needs dxcompiler.dll (set ASSETRIPPER_DXC_PATH, or install a Unity editor or the Windows SDK).";

	private const string LibraryName = "dxcompiler.dll";
	private const string ValidatorName = "dxil.dll";

	private static readonly Guid CompilerClass = new("73e22d93-e6ce-47f3-b5bf-f0664f39c1b0");
	private static readonly Guid CompilerInterface = new("228B4687-5A6A-4730-900C-9702B2203F54");
	private static readonly Guid ResultInterface = new("58346CDA-DDE7-4497-9461-6F87AF5E0659");
	private static readonly Lazy<CreateInstance?> Factory = new(Load);
	private static readonly Lock CompileLock = new();

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate int CreateInstance(in Guid classId, in Guid interfaceId, out nint instance);

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate int CompileFunction(nint self, in DxcBuffer source, nint[] arguments, uint argumentCount, nint includeHandler, in Guid interfaceId, out nint result);

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate int DisassembleFunction(nint self, in DxcBuffer program, in Guid interfaceId, out nint result);

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate int GetStatusFunction(nint self, out int status);

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate int GetBlobFunction(nint self, out nint blob);

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate nint GetBufferPointerFunction(nint self);

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate nuint GetBufferSizeFunction(nint self);

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate uint ReleaseFunction(nint self);

	/// <summary>
	/// The source or program buffer of Compile and Disassemble.
	/// </summary>
	[StructLayout(LayoutKind.Sequential)]
	private readonly struct DxcBuffer(nint pointer, nuint size, uint encoding)
	{
		public readonly nint Pointer = pointer;
		public readonly nuint Size = size;
		public readonly uint Encoding = encoding;
	}

	/// <summary>
	/// The result of a compile: whether it succeeded, the messages and the program container.
	/// </summary>
	/// <param name="Success">Whether the compile succeeded.</param>
	/// <param name="Messages">The errors and warnings.</param>
	/// <param name="Program">The DXIL container, empty when the compile failed.</param>
	public sealed record class Result(bool Success, string Messages, byte[] Program);

	/// <summary>
	/// Whether a compiler was found and loads.
	/// </summary>
	public static bool IsAvailable => OperatingSystem.IsWindows() && Factory.Value is not null;

	/// <summary>
	/// Compiles <paramref name="source"/> for <paramref name="profile"/>, such as ps_6_0, with HLSL 2018 rules as Unity does.
	/// </summary>
	public static Result Compile(string source, string entryPoint, string profile, params string[] extraArguments)
	{
		CreateInstance factory = Factory.Value ?? throw new InvalidOperationException(Requirement);
		List<string> arguments = ["-E", entryPoint, "-T", profile, "-HV", "2018", .. extraArguments];
		lock (CompileLock)
		{
			Check(factory(CompilerClass, CompilerInterface, out nint compiler));
			nint[] argumentPointers = arguments.Select(Marshal.StringToCoTaskMemUni).ToArray();
			byte[] sourceBytes = Encoding.UTF8.GetBytes(source);
			GCHandle sourceHandle = GCHandle.Alloc(sourceBytes, GCHandleType.Pinned);
			nint result = 0;
			try
			{
				DxcBuffer buffer = new(sourceHandle.AddrOfPinnedObject(), (nuint)sourceBytes.Length, 65001);
				Check(Method<CompileFunction>(compiler, 3)(compiler, buffer, argumentPointers, (uint)argumentPointers.Length, 0, ResultInterface, out result));
				Check(Method<GetStatusFunction>(result, 3)(result, out int status));
				string messages = ReadText(result, 5);
				byte[] program = status >= 0 ? ReadBytes(result, 4) : [];
				return new Result(status >= 0, messages, program);
			}
			finally
			{
				Release(result);
				Release(compiler);
				sourceHandle.Free();
				foreach (nint pointer in argumentPointers)
				{
					Marshal.FreeCoTaskMem(pointer);
				}
			}
		}
	}

	/// <summary>
	/// Disassembles a DXIL container to LLVM assembly text.
	/// </summary>
	public static string Disassemble(byte[] program)
	{
		CreateInstance factory = Factory.Value ?? throw new InvalidOperationException(Requirement);
		lock (CompileLock)
		{
			Check(factory(CompilerClass, CompilerInterface, out nint compiler));
			GCHandle programHandle = GCHandle.Alloc(program, GCHandleType.Pinned);
			nint result = 0;
			try
			{
				DxcBuffer buffer = new(programHandle.AddrOfPinnedObject(), (nuint)program.Length, 0);
				Check(Method<DisassembleFunction>(compiler, 4)(compiler, buffer, ResultInterface, out result));
				return ReadText(result, 4);
			}
			finally
			{
				Release(result);
				Release(compiler);
				programHandle.Free();
			}
		}
	}

	private static CreateInstance? Load()
	{
		if (!OperatingSystem.IsWindows())
		{
			return null;
		}
		foreach (string folder in GetCandidateFolders())
		{
			string library = Path.Combine(folder, LibraryName);
			if (!File.Exists(library))
			{
				continue;
			}
			try
			{
				// The validator signs the output; loading it first lets the compiler find it in this folder.
				string validator = Path.Combine(folder, ValidatorName);
				if (File.Exists(validator))
				{
					NativeLibrary.Load(validator);
				}
				nint handle = NativeLibrary.Load(library);
				return Marshal.GetDelegateForFunctionPointer<CreateInstance>(NativeLibrary.GetExport(handle, "DxcCreateInstance"));
			}
			catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
			{
				continue;
			}
		}
		return null;
	}

	private static IEnumerable<string> GetCandidateFolders()
	{
		string? configured = Environment.GetEnvironmentVariable("ASSETRIPPER_DXC_PATH");
		if (!string.IsNullOrEmpty(configured))
		{
			yield return configured;
		}
		string editors = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor");
		if (Directory.Exists(editors))
		{
			foreach (string editor in Directory.GetDirectories(editors).OrderDescending(StringComparer.Ordinal))
			{
				yield return Path.Combine(editor, "Editor", "Data", "Tools");
			}
		}
		string kits = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Windows Kits", "10", "bin");
		if (Directory.Exists(kits))
		{
			foreach (string version in Directory.GetDirectories(kits).OrderDescending(StringComparer.Ordinal))
			{
				yield return Path.Combine(version, "x64");
			}
		}
	}

	private static T Method<T>(nint instance, int slot) where T : Delegate
	{
		nint vtable = Marshal.ReadIntPtr(instance);
		return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vtable, slot * IntPtr.Size));
	}

	private static byte[] ReadBytes(nint result, int slot)
	{
		Check(Method<GetBlobFunction>(result, slot)(result, out nint blob));
		if (blob == 0)
		{
			return [];
		}
		try
		{
			nint pointer = Method<GetBufferPointerFunction>(blob, 3)(blob);
			int size = checked((int)Method<GetBufferSizeFunction>(blob, 4)(blob));
			byte[] bytes = new byte[size];
			if (size > 0)
			{
				Marshal.Copy(pointer, bytes, 0, size);
			}
			return bytes;
		}
		finally
		{
			Release(blob);
		}
	}

	private static string ReadText(nint result, int slot)
	{
		byte[] bytes = ReadBytes(result, slot);
		int terminator = Array.IndexOf(bytes, (byte)0);
		return Encoding.UTF8.GetString(bytes, 0, terminator >= 0 ? terminator : bytes.Length);
	}

	private static void Release(nint instance)
	{
		if (instance != 0)
		{
			Method<ReleaseFunction>(instance, 2)(instance);
		}
	}

	private static void Check(int result)
	{
		if (result < 0)
		{
			Marshal.ThrowExceptionForHR(result);
		}
	}
}
