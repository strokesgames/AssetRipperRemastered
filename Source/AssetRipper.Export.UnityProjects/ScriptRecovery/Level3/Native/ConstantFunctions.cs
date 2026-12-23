using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Concurrent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Recognizes the methods whose machine code does nothing, or only returns a constant.
/// </summary>
/// <remarks>
/// It only looks at a few instructions, so it needs nothing that is known about calls. A method that it does not understand is not one of
/// them.
/// </remarks>
internal sealed class ConstantFunctions : IConstantFunctions
{
	private const int MaximumInstructions = 4;

	private readonly IGameMethods methods;
	private readonly IMethodCodeReader codeReader;
	private readonly ICallingConvention convention;
	private readonly ITypeLayout types;
	private readonly EngineLimits limits;
	private readonly ConcurrentDictionary<ManagedMethod, bool> known = new();
	private readonly ConcurrentDictionary<ulong, bool> others = new();

	public ConstantFunctions(IGameMethods methods, IMethodCodeReader codeReader, ICallingConvention convention, ITypeLayout types, EngineLimits limits)
	{
		this.methods = methods;
		this.codeReader = codeReader;
		this.convention = convention;
		this.types = types;
		this.limits = limits;
	}

	/// <inheritdoc/>
	public bool IsConstant(ManagedMethod method)
	{
		// Many methods can have the same code, and most of it does something.
		return methods.GetAddress(method) is { } address && !others.ContainsKey(address) && known.GetOrAdd(method, m => Find(m, address));
	}

	private bool Find(ManagedMethod method, ulong start)
	{
		try
		{
			MethodCode code = codeReader.Read(start);
			InstructionReader reader = InstructionReader.Create(code.Processor, code.Bytes[0], code.Ranges[0].Start);
			TermFactory terms = new(limits);
			MethodEntry entry = new(method, convention, types, terms);
			NativeState state = entry.CreateState();
			UnusedMemory memory = new(terms);
			ulong address = start;
			for (int i = 0; i < MaximumInstructions && reader.Read(address) is { } instruction; i++)
			{
				if (instruction.IsPlainReturn)
				{
					return method.ReturnType.Kind is ManagedTypeKind.Void || IsConstant(entry.ReadReturnValue(state));
				}
				if (instruction.FlowControl is not FlowControl.Next || instruction.IsDivision || instruction.IsAtomic || instruction.MayStore)
				{
					break;
				}
				instruction.Execute(terms, state, memory);
				if (memory.IsUsed)
				{
					break;
				}
				address = instruction.NextIP;
			}
			others.TryAdd(start, true);
			return false;
		}
		catch (StubException)
		{
			return false;
		}
	}

	private static bool IsConstant(Term value)
	{
		return value.IsConstant || (value.Kind is TermKind.Aggregate && value.Arguments.All(IsConstant));
	}

	/// <summary>
	/// Notices that code uses the memory, which no constant needs.
	/// </summary>
	private sealed class UnusedMemory : INativeMemory
	{
		private readonly TermFactory terms;

		/// <summary>
		/// Whether anything was read or written.
		/// </summary>
		public bool IsUsed { get; private set; }

		public UnusedMemory(TermFactory terms)
		{
			this.terms = terms;
		}

		/// <inheritdoc/>
		public Term Load(NativeState state, ulong origin, Term address, int width)
		{
			IsUsed = true;
			return terms.Constant(UInt128.Zero, width);
		}

		/// <inheritdoc/>
		public void Store(NativeState state, ulong origin, Term address, Term value)
		{
			IsUsed = true;
		}
	}
}
