using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Finds the mathematical functions of the C runtime that is a part of a Windows binary.
/// </summary>
/// <remarks>
/// <para>
/// Unity links this runtime statically, so nothing in the binary has the name of <c>sinf</c> or <c>ceil</c>. But it comes with the compiler
/// and is the same in every game that was built with the same version. A function is known if its code is exactly the one of the
/// runtime, except for the distances to functions and constants, which the linker puts in: see <see cref="MathFingerprints"/>.
/// </para>
/// <para>
/// Newer versions look at the processor first and then jump to one of two functions. Such a function is known if both of them are known and
/// compute the same.
/// </para>
/// </remarks>
internal sealed class MathLibrary
{
	private readonly INativeImage image;

	public MathLibrary(INativeImage image)
	{
		this.image = image;
	}

	/// <summary>
	/// The function that starts at an address, or null if it is none of these.
	/// </summary>
	public NativeNumberFunction? Find(ulong address)
	{
		if (image.Platform is not NativePlatform.Windows || !image.IsExecutable(address))
		{
			return null;
		}
		if (Match(address, out byte[] code) is not { } fingerprint)
		{
			return null;
		}
		return fingerprint.Function ?? (FindTargets(address, code) is (ulong first, ulong second) && FindFunction(first) is { } function && FindFunction(second) == function ? function : null);
	}

	private NativeNumberFunction? FindFunction(ulong address)
	{
		return Match(address, out _) is { } fingerprint ? fingerprint.Function : null;
	}

	/// <summary>
	/// The functions between which one that looks at the processor decides, or null if it does something else.
	/// </summary>
	private static (ulong, ulong)? FindTargets(ulong address, byte[] code)
	{
		List<ulong> targets = [];
		Decoder decoder = CreateDecoder(code, address);
		while (decoder.IP < address + (uint)code.Length)
		{
			Instruction instruction = decoder.Decode();
			if (instruction.Op0Kind is OpKind.NearBranch64)
			{
				targets.Add(instruction.NearBranchTarget);
			}
		}
		return targets is [ulong first, ulong second] ? (first, second) : null;
	}

	/// <param name="address">The address of the function.</param>
	/// <param name="code">Its bytes if there is a fingerprint for it.</param>
	private MathFingerprint? Match(ulong address, out byte[] code)
	{
		code = [];
		Span<byte> start = stackalloc byte[sizeof(ushort)];
		if (!image.TryRead(address, start))
		{
			return null;
		}
		// Many functions start with the same bytes, but hardly any of them could also end where one of the library does.
		HashSet<int>? ends = null;
		string? hash = null;
		foreach (MathFingerprint fingerprint in MathFingerprints.Find(BinaryPrimitives.ReadUInt16LittleEndian(start)))
		{
			ends ??= FindEnds(address);
			if (!ends.Contains(fingerprint.Length))
			{
				continue;
			}
			if (code.Length != fingerprint.Length)
			{
				code = new byte[fingerprint.Length];
				hash = image.TryRead(address, code) ? GetHash(code, address) : null;
			}
			if (hash is not null && hash == fingerprint.Hash)
			{
				return fingerprint;
			}
		}
		return null;
	}

	/// <summary>
	/// The lengths that a function could have: behind each instruction after which the code does not have to go on.
	/// </summary>
	private HashSet<int> FindEnds(ulong address)
	{
		byte[] code = image.ReadAvailable(address, MathFingerprints.MaximumLength);
		HashSet<int> ends = [];
		bool isEnd = false;
		Decoder decoder = CreateDecoder(code, address);
		while (decoder.IP < address + (uint)code.Length)
		{
			Instruction instruction = decoder.Decode();
			if (instruction.IsInvalid)
			{
				break;
			}
			// One function is filled up with empty instructions.
			isEnd = instruction.FlowControl is not (FlowControl.Next or FlowControl.ConditionalBranch) || (isEnd && instruction.Mnemonic is Mnemonic.Nop);
			if (isEnd)
			{
				ends.Add((int)(instruction.NextIP - address));
			}
		}
		return ends;
	}

	/// <summary>
	/// The first half of the SHA-256 of some code without what the linker writes into it, or null if it is not a whole number of
	/// instructions.
	/// </summary>
	/// <param name="code">The code.</param>
	/// <param name="address">Its address.</param>
	internal static string? GetHash(ReadOnlySpan<byte> code, ulong address)
	{
		byte[] result = code.ToArray();
		ulong end = address + (uint)code.Length;
		Decoder decoder = CreateDecoder(code.ToArray(), address);
		while (decoder.IP < end)
		{
			Instruction instruction = decoder.Decode();
			if (instruction.IsInvalid || instruction.NextIP > end)
			{
				return null;
			}
			ConstantOffsets offsets = decoder.GetConstantOffsets(instruction);
			Span<byte> bytes = result.AsSpan((int)(instruction.IP - address), instruction.Length);
			if (offsets.DisplacementSize == sizeof(int) && instruction.MemoryBase is not Register.RSP)
			{
				// A constant, or a table from the start of the image on.
				bytes.Slice(offsets.DisplacementOffset, sizeof(int)).Clear();
			}
			if (offsets.ImmediateSize == sizeof(int) && instruction.Op0Kind is OpKind.NearBranch64 && (instruction.NearBranchTarget < address || instruction.NearBranchTarget >= end))
			{
				bytes.Slice(offsets.ImmediateOffset, sizeof(int)).Clear();
			}
		}
		return Convert.ToHexString(SHA256.HashData(result).AsSpan(0, MathFingerprint.HashSize));
	}

	private static Decoder CreateDecoder(byte[] code, ulong address)
	{
		return Decoder.Create(64, new ByteArrayCodeReader(code), address);
	}
}
