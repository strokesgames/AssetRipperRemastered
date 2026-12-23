using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds the methods whose code a function repeats.
/// </summary>
/// <remarks>
/// <para>
/// IL2CPP marks some methods as inline and writes them into every C++ file that uses them. If the native compiler does not put such a
/// method into its callers, each file has a function of its own for it, and the tables of the game only know one of them. The others look
/// like functions of the runtime.
/// </para>
/// <para>
/// Two functions are only the same if all their instructions are, and if everything that they use is at the same address or is again the
/// same function. The one exception is the variable that says whether a method has loaded its metadata, which every copy has for itself.
/// </para>
/// </remarks>
internal sealed class CodeCopies
{
	private const int MaximumInstructions = 1500;
	private const int MaximumDepth = 6;
	private const int KeyInstructions = 12;

	private readonly LifterServices services;
	private readonly FunctionReader functions;
	private readonly EngineLimits limits;
	private readonly ConcurrentDictionary<ulong, ImmutableArray<ulong>> originals = new();
	private readonly Lazy<ILookup<int, ulong>> methodsByKey;

	/// <summary>
	/// Prepares a game.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="unwindTable">Where the functions of the binary start and end.</param>
	/// <param name="limits">The limits for a method.</param>
	public CodeCopies(LifterServices services, IUnwindTable unwindTable, EngineLimits limits)
	{
		this.services = services;
		this.limits = limits with { Instructions = MaximumInstructions };
		functions = new FunctionReader(services.Image, unwindTable, limits);
		// All threads can wait for this at once, so it must not need any of them.
		methodsByKey = new Lazy<ILookup<int, ulong>>(() => services.Methods.Addresses
			.Select(a => (Address: a, Key: GetKey(a)))
			.Where(m => m.Key is not null)
			.ToLookup(m => m.Key!.Value, m => m.Address));
	}

	/// <summary>
	/// The addresses of the methods that have the same code as a function.
	/// </summary>
	/// <param name="address">The address of a function that is no managed method and has no role.</param>
	public ImmutableArray<ulong> Find(ulong address)
	{
		return originals.GetOrAdd(address, FindOriginals);
	}

	private ImmutableArray<ulong> FindOriginals(ulong address)
	{
		if (GetKey(address) is not { } key)
		{
			return [];
		}
		// The function is compared with many others, but it is read only once.
		Dictionary<ulong, FunctionCode> read = [];
		return [.. methodsByKey.Value[key].Where(m => new Comparison(this, read).AreSame(address, m, 0))];
	}

	/// <summary>
	/// Whether two functions are copies of each other.
	/// </summary>
	public bool AreSame(ulong first, ulong second)
	{
		return new Comparison(this, []).AreSame(first, second, 0);
	}

	/// <summary>
	/// A number that is the same for all copies of a function, made from its first instructions. Null if they cannot be decoded.
	/// </summary>
	private int? GetKey(ulong address)
	{
		Span<byte> bytes = stackalloc byte[KeyInstructions * 8];
		while (!services.Image.TryRead(address, bytes))
		{
			if (bytes.Length <= 8)
			{
				return null;
			}
			bytes = bytes[..(bytes.Length / 2)];
		}
		if (services.Image.Platform.GetProcessor() is NativeProcessor.Arm64)
		{
			return Arm64CodeComparison.GetKey(address, bytes, KeyInstructions);
		}
		Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(bytes.ToArray()), address);
		HashCode key = new();
		for (int i = 0; i < KeyInstructions; i++)
		{
			Instruction instruction = decoder.Decode();
			if (instruction.IsInvalid)
			{
				break;
			}
			key.Add(instruction.Code);
			key.Add(instruction.Op0Register);
			key.Add(instruction.Op1Register);
			bool hasMemory = instruction.Op0Kind is OpKind.Memory || instruction.Op1Kind is OpKind.Memory;
			if (hasMemory && !instruction.IsIPRelativeMemoryOperand)
			{
				key.Add(instruction.MemoryBase);
				key.Add(instruction.MemoryDisplacement64);
			}
			if (instruction.FlowControl is FlowControl.Return or FlowControl.UnconditionalBranch or FlowControl.IndirectBranch)
			{
				break;
			}
		}
		return key.ToHashCode();
	}

	private MethodCode? ReadCode(ulong address)
	{
		return functions.Read(address, out MethodCode? code, out bool hasHandler) is null && !hasHandler ? code : null;
	}

	private ControlFlowGraph? CreateGraph(MethodCode code)
	{
		try
		{
			return new ControlFlowGraph(code, limits, services.IsFunction, services.NeverReturns);
		}
		catch (StubException)
		{
			// A function that is not understood is no copy.
			return null;
		}
	}

	/// <summary>
	/// The comparison of two functions and of what they call.
	/// </summary>
	private sealed class Comparison(CodeCopies owner, Dictionary<ulong, FunctionCode> read)
	{
		private readonly HashSet<(ulong, ulong)> assumed = [];
		private readonly Dictionary<ulong, ulong> flags = [];
		private readonly Dictionary<ulong, ulong> otherFlags = [];

		public bool AreSame(ulong first, ulong second, int depth)
		{
			// Two functions that call each other are the same if nothing else differs.
			if (first == second || !assumed.Add((first, second)))
			{
				return true;
			}
			// Dividing a function into blocks takes much longer than reading it, and most functions with the same start have another length.
			if (depth > MaximumDepth || !HaveSameLength(Read(first).Code, Read(second).Code)
				|| Read(first).Graph is not { } a || Read(second).Graph is not { } b || a.Blocks.Count != b.Blocks.Count)
			{
				return false;
			}
			if (!a.Blocks.Zip(b.Blocks).All(p => p.First.Address - first == p.Second.Address - second && p.First.Instructions.Length == p.Second.Instructions.Length))
			{
				return false;
			}
			if (owner.services.Image.Platform.GetProcessor() is NativeProcessor.Arm64)
			{
				return new Arm64CodeComparison(a, b, (x, y) => AreSame(x, y, depth + 1), IsSameFlag).AreSame();
			}
			return a.Blocks.Zip(b.Blocks).All(p => p.First.Instructions.Zip(p.Second.Instructions).All(i => i is (X86Instruction x, X86Instruction y) && AreSame(a, x, b, y, depth)));
		}

		private static bool HaveSameLength(MethodCode? a, MethodCode? b)
		{
			return a is not null && b is not null && (!a.IsExact || !b.IsExact || a.Ranges[0].Length == b.Ranges[0].Length);
		}

		private FunctionCode Read(ulong address)
		{
			if (!read.TryGetValue(address, out FunctionCode? code))
			{
				code = new FunctionCode(owner, address);
				read.Add(address, code);
			}
			return code;
		}

		private bool AreSame(ControlFlowGraph a, X86Instruction firstInstruction, ControlFlowGraph b, X86Instruction secondInstruction, int depth)
		{
			Instruction first = firstInstruction.Value;
			Instruction second = secondInstruction.Value;
			if (first.Code != second.Code || first.Length != second.Length || first.HasLockPrefix != second.HasLockPrefix
				|| first.HasRepPrefix != second.HasRepPrefix || first.HasRepnePrefix != second.HasRepnePrefix || first.SegmentPrefix != second.SegmentPrefix)
			{
				return false;
			}
			for (int i = 0; i < first.OpCount; i++)
			{
				bool isSame = first.GetOpKind(i) == second.GetOpKind(i) && first.GetOpKind(i) switch
				{
					OpKind.Register => first.GetOpRegister(i) == second.GetOpRegister(i),
					OpKind.Memory => IsSameMemory(first, second),
					OpKind.NearBranch64 => a.TryGetInnerTarget(firstInstruction, out ulong inner)
						? b.TryGetInnerTarget(secondInstruction, out ulong otherInner) && inner - a.Address == otherInner - b.Address
						: AreSame(first.NearBranchTarget, second.NearBranchTarget, depth + 1),
					OpKind.NearBranch16 or OpKind.NearBranch32 or OpKind.FarBranch16 or OpKind.FarBranch32 => false,
					>= OpKind.Immediate8 and <= OpKind.Immediate32to64 => first.GetImmediate(i) == second.GetImmediate(i),
					// The rest are the fixed registers of string instructions.
					_ => true,
				};
				if (!isSame)
				{
					return false;
				}
			}
			return true;
		}

		private bool IsSameMemory(in Instruction first, in Instruction second)
		{
			if (first.IsIPRelativeMemoryOperand && second.IsIPRelativeMemoryOperand)
			{
				ulong a = first.IPRelativeMemoryAddress;
				ulong b = second.IPRelativeMemoryAddress;
				return first.MemorySize is MemorySize.UInt8 or MemorySize.Int8 ? IsSameFlag(a, b) : a == b;
			}
			return first.MemoryBase == second.MemoryBase && first.MemoryIndex == second.MemoryIndex && first.MemoryIndexScale == second.MemoryIndexScale
				&& first.MemoryDisplacement64 == second.MemoryDisplacement64 && first.MemorySize == second.MemorySize;
		}

		/// <summary>
		/// Whether two variables of one byte always take the place of each other.
		/// </summary>
		/// <remarks>
		/// It has to see variables that both functions share too, because one of them could read the shared variable and write another one.
		/// </remarks>
		private bool IsSameFlag(ulong a, ulong b)
		{
			if (a != b && (owner.services.Image.IsReadOnly(a, 1) || owner.services.Image.IsReadOnly(b, 1)))
			{
				return false;
			}
			flags.TryAdd(a, b);
			otherFlags.TryAdd(b, a);
			return flags[a] == b && otherFlags[b] == a;
		}
	}

	/// <summary>
	/// The code of a function, and its blocks if somebody needs them.
	/// </summary>
	private sealed class FunctionCode
	{
		private readonly Lazy<ControlFlowGraph?> graph;

		/// <summary>
		/// The code, or null if it cannot be compared.
		/// </summary>
		public MethodCode? Code { get; }

		/// <summary>
		/// The blocks, or null if the code is not understood.
		/// </summary>
		public ControlFlowGraph? Graph => graph.Value;

		public FunctionCode(CodeCopies owner, ulong address)
		{
			Code = owner.ReadCode(address);
			graph = new Lazy<ControlFlowGraph?>(() => Code is null ? null : owner.CreateGraph(Code), LazyThreadSafetyMode.None);
		}
	}
}
