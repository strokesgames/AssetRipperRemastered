using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Fixers;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// The conversion of memory instructions: raw and structured loads and stores, atomics, counters, barriers, buffer queries
/// and the thread group shared memory and thread group declarations of compute programs.
/// </summary>
/// <remarks>
/// <para>
/// Raw and structured buffers, typed views and thread group memory are all addressed the same way in DXBC, so one set of
/// USIL instructions covers them; the writer turns each into the HLSL of the declared object.
/// </para>
/// <para>
/// After the program is converted, <see cref="ResolveMemoryAccesses"/> recovers what DXBC only shows through use: append and
/// consume buffers, the element type of typed views, and the integer type of the dwords that signed atomics change.
/// </para>
/// </remarks>
internal sealed partial class DirectXProgramToUsil
{
	/// <summary>
	/// The force early depth stencil bit of <see cref="ShdrDeclaration.GlobalFlags"/>.
	/// </summary>
	private const int ForceEarlyDepthStencilFlag = 4;

	private const uint GloballyCoherentBit = 0x10000;
	private const uint RasterizerOrderedBit = 0x20000;
	private const uint OrderPreservingCounterBit = 0x800000;

	/// <summary>
	/// The flags of a UAV declaration.
	/// </summary>
	private readonly record struct UavFlags(bool GloballyCoherent, bool RasterizerOrdered, bool HasCounter);

	private static UavFlags GetUavFlags(ShdrInstruction inst)
	{
		uint token = inst.Token;
		return new UavFlags(
			(token & GloballyCoherentBit) != 0,
			(token & RasterizerOrderedBit) != 0,
			inst.Opcode == Opcode.dcl_uav_structured && (token & OrderPreservingCounterBit) != 0);
	}

	/// <summary>
	/// Whether an operand is memory that loads, stores and atomics can address: a resource, a view or thread group memory.
	/// </summary>
	private static bool IsMemoryOperand(ShdrOperand operand)
	{
		return operand.Type is Operand.Resource or Operand.UnorderedAccessView or Operand.ThreadGroupSharedMemory;
	}

	/// <summary>
	/// Converts the memory instructions and declarations this part handles.
	/// </summary>
	/// <returns>Whether the instruction was handled.</returns>
	private bool ConvertMemoryInstruction(ShdrInstruction inst)
	{
		switch (inst.Opcode)
		{
			case Opcode.dcl_tgsm_raw:
				DeclareThreadGroupMemory(inst, true);
				return true;
			case Opcode.dcl_tgsm_structured:
				DeclareThreadGroupMemory(inst, false);
				return true;
			case Opcode.dcl_thread_group:
				Shader.ThreadGroupSize = [.. inst.Declaration!.ThreadGroupSize];
				return true;
			case Opcode.store_raw:
				Store(inst, UsilInstructionType.StoreRaw, 2);
				return true;
			case Opcode.store_structured:
				Store(inst, UsilInstructionType.StoreStructured, 3);
				return true;
			case Opcode.atomic_and:
				Atomic(inst, UsilAtomicOperation.And, false);
				return true;
			case Opcode.atomic_or:
				Atomic(inst, UsilAtomicOperation.Or, false);
				return true;
			case Opcode.atomic_xor:
				Atomic(inst, UsilAtomicOperation.Xor, false);
				return true;
			case Opcode.atomic_cmp_store:
				Atomic(inst, UsilAtomicOperation.CompareStore, false);
				return true;
			case Opcode.atomic_iadd:
				Atomic(inst, UsilAtomicOperation.Add, false);
				return true;
			case Opcode.atomic_imax:
				Atomic(inst, UsilAtomicOperation.MaxSigned, false);
				return true;
			case Opcode.atomic_imin:
				Atomic(inst, UsilAtomicOperation.MinSigned, false);
				return true;
			case Opcode.atomic_umax:
				Atomic(inst, UsilAtomicOperation.MaxUnsigned, false);
				return true;
			case Opcode.atomic_umin:
				Atomic(inst, UsilAtomicOperation.MinUnsigned, false);
				return true;
			case Opcode.imm_atomic_iadd:
				Atomic(inst, UsilAtomicOperation.Add, true);
				return true;
			case Opcode.imm_atomic_and:
				Atomic(inst, UsilAtomicOperation.And, true);
				return true;
			case Opcode.imm_atomic_or:
				Atomic(inst, UsilAtomicOperation.Or, true);
				return true;
			case Opcode.imm_atomic_xor:
				Atomic(inst, UsilAtomicOperation.Xor, true);
				return true;
			case Opcode.imm_atomic_exch:
				Atomic(inst, UsilAtomicOperation.Exchange, true);
				return true;
			case Opcode.imm_atomic_cmp_exch:
				Atomic(inst, UsilAtomicOperation.CompareExchange, true);
				return true;
			case Opcode.imm_atomic_imax:
				Atomic(inst, UsilAtomicOperation.MaxSigned, true);
				return true;
			case Opcode.imm_atomic_imin:
				Atomic(inst, UsilAtomicOperation.MinSigned, true);
				return true;
			case Opcode.imm_atomic_umax:
				Atomic(inst, UsilAtomicOperation.MaxUnsigned, true);
				return true;
			case Opcode.imm_atomic_umin:
				Atomic(inst, UsilAtomicOperation.MinUnsigned, true);
				return true;
			case Opcode.imm_atomic_alloc:
				Counter(inst, UsilInstructionType.IncrementCounter);
				return true;
			case Opcode.imm_atomic_consume:
				Counter(inst, UsilInstructionType.DecrementCounter);
				return true;
			case Opcode.sync:
				Barrier(inst);
				return true;
			case Opcode.bufinfo:
				BufferInfo(inst);
				return true;
			default:
				return false;
		}
	}

	private void DeclareThreadGroupMemory(ShdrInstruction inst, bool raw)
	{
		ShdrDeclaration declaration = inst.Declaration!;
		if (declaration.Operand is not { } operand)
		{
			return;
		}
		int register = operand.GetIndex(0);
		// Raw memory is declared in bytes, structured memory as a stride and an element count.
		UsilThreadGroupMemory memory = raw
			? new UsilThreadGroupMemory(register, 4, Math.Max(declaration.Count / 4, 1), true)
			: new UsilThreadGroupMemory(register, declaration.Stride, Math.Max(declaration.Count, 1), false);
		Shader.ThreadGroupMemory[register] = memory;
	}

	private void Store(ShdrInstruction inst, UsilInstructionType type, int valueIndex)
	{
		// store_raw dest.mask, byteAddress, value; store_structured dest.mask, index, byteOffset, value.
		ShdrOperand dest = inst.Operands[0];
		if (!IsMemoryOperand(dest) || dest.Swizzle.Length == 0)
		{
			Unsupported(inst);
			return;
		}
		ShdrOperand value = inst.Operands[valueIndex];
		UsilInstruction usilInst = new();
		usilInst.InstructionType = type;
		usilInst.SrcOperands.Add(Fill(dest, dest.Swizzle, ImmediateKind.Int));
		for (int i = 1; i < valueIndex; i++)
		{
			ShdrOperand address = inst.Operands[i];
			usilInst.SrcOperands.Add(Fill(address, TakeLanes(address.Swizzle, 1), ImmediateKind.Int));
		}
		usilInst.SrcOperands.Add(Fill(value, MapMask(dest.Swizzle, value.Swizzle), ImmediateKind.Typeless));
		Instructions.Add(usilInst);
	}

	private void Atomic(ShdrInstruction inst, UsilAtomicOperation operation, bool returnsOriginal)
	{
		// atomic_op dest, address, value[, value]; imm_atomic_op original, dest, address, value[, value].
		int first = returnsOriginal ? 1 : 0;
		ShdrOperand target = inst.Operands[first];
		if (!IsMemoryOperand(target))
		{
			Unsupported(inst);
			return;
		}
		ShdrOperand address = inst.Operands[first + 1];
		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.AtomicOperation;
		if (returnsOriginal)
		{
			ShdrOperand original = inst.Operands[0];
			usilInst.DestOperand = Fill(original, original.Swizzle, ImmediateKind.Int);
		}
		usilInst.SrcOperands.Add(Fill(target, UsilConstants.XyzwMask[..1], ImmediateKind.Int));
		usilInst.SrcOperands.Add(Fill(address, TakeLanes(address.Swizzle, GetAddressLaneCount(target)), ImmediateKind.Int));
		for (int i = first + 2; i < inst.Operands.Count; i++)
		{
			ShdrOperand value = inst.Operands[i];
			usilInst.SrcOperands.Add(Fill(value, TakeLanes(value.Swizzle, 1), ImmediateKind.Int));
		}
		usilInst.SrcOperands.Add(new UsilOperand((int)operation));
		Instructions.Add(usilInst);
	}

	/// <summary>
	/// The number of address components an atomic operation passes: two (element and byte offset) for structured memory,
	/// one byte address for raw memory and one per dimension for typed views.
	/// </summary>
	private int GetAddressLaneCount(ShdrOperand target)
	{
		int register = target.GetIndex(0);
		if (target.Type == Operand.ThreadGroupSharedMemory)
		{
			return Shader.ThreadGroupMemory.TryGetValue(register, out UsilThreadGroupMemory? memory) && !memory.IsRaw ? 2 : 1;
		}
		Shader.Uavs.TryGetValue(register, out UsilResource? view);
		return view?.Type switch
		{
			UsilResourceType.StructuredBuffer => 2,
			UsilResourceType.ByteAddressBuffer => 1,
			_ => GetViewCoordinateCount(view),
		};
	}

	private void Counter(ShdrInstruction inst, UsilInstructionType type)
	{
		// imm_atomic_alloc original, view; imm_atomic_consume count, view.
		ShdrOperand dest = inst.Operands[0];
		ShdrOperand view = inst.Operands[1];
		UsilInstruction usilInst = new();
		usilInst.InstructionType = type;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Int);
		usilInst.SrcOperands.Add(Fill(view, UsilConstants.XyzwMask[..1], ImmediateKind.Int));
		Instructions.Add(usilInst);
	}

	private void Barrier(ShdrInstruction inst)
	{
		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.Barrier;
		usilInst.SrcOperands.Add(new UsilOperand(unchecked((int)inst.Controls)));
		Instructions.Add(usilInst);
	}

	private void BufferInfo(ShdrInstruction inst)
	{
		// bufinfo dest, resource: the element count, moved into the destination lanes by the resource swizzle.
		ShdrOperand dest = inst.Operands[0];
		ShdrOperand resource = inst.Operands[1];
		if (resource.Type is not (Operand.Resource or Operand.UnorderedAccessView))
		{
			Unsupported(inst);
			return;
		}
		UsilInstruction usilInst = new();
		usilInst.InstructionType = UsilInstructionType.BufferInfo;
		usilInst.DestOperand = Fill(dest, dest.Swizzle, ImmediateKind.Int);
		usilInst.SrcOperands.Add(Fill(resource, MapMask(dest.Swizzle, resource.Swizzle), ImmediateKind.Int));
		Instructions.Add(usilInst);
	}

	/// <summary>
	/// Recovers the buffer kinds and element types that only the uses show, after the whole program is converted.
	/// </summary>
	private void ResolveMemoryAccesses()
	{
		ResolveMemoryAccessesTogether([this]);
	}

	/// <summary>
	/// Recovers the buffer kinds and element types of programs that share one set of declarations from the uses in all of them.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The control point program of a hull shader and each of its fork and join phases are separate programs, but the hull
	/// shader declares its resources once, and the declarations that are written are those of the control point program. So
	/// the uses in every program decide each view, and every program gets the same declaration.
	/// </para>
	/// <para>
	/// An append or consume buffer is proven by following the element index within one program, so a view that several of
	/// the programs use is one only when it is one in each of them, see <see cref="FindViewsThatAreNotCounterBuffersEverywhere"/>.
	/// </para>
	/// </remarks>
	private static void ResolveMemoryAccessesTogether(IReadOnlyList<DirectXProgramToUsil> programs)
	{
		HashSet<int> ungroupableViews = programs.Count > 1 ? FindViewsThatAreNotCounterBuffersEverywhere(programs) : [];
		Dictionary<int, UsilViewComponents> evidence = [];
		foreach (DirectXProgramToUsil program in programs)
		{
			program.ResolveCounterBuffers(ungroupableViews);
			program.CollectTypedViewEvidence(evidence);
		}
		foreach (DirectXProgramToUsil program in programs)
		{
			program.ApplyTypedViewEvidence(evidence);
			program.ResolveSignedElements();
		}
		if (programs.Count > 1)
		{
			ShareViewDeclarations(programs);
		}
	}

	/// <summary>
	/// Turns counter allocations of append and consume buffers into Append and Consume.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <c>Append(value)</c> compiles to <c>imm_atomic_alloc</c>, which returns the index of a new element, followed by
	/// <c>store_structured</c> instructions that write the value to that element; <c>Consume()</c> compiles to
	/// <c>imm_atomic_consume</c> followed by <c>ld_structured</c> instructions that read it. HLSL cannot address the elements of
	/// those buffers, so the stores (or loads) of one index become writes to (or reads from) a local element, and the
	/// allocation becomes the Append or Consume call. This works when the index is used by nothing else, which is what the
	/// compiler generates; the reaching definitions prove it.
	/// </para>
	/// <para>
	/// A view whose counter the program moves without such a group is written as a <c>RWStructuredBuffer</c> with
	/// <c>IncrementCounter</c> or <c>DecrementCounter</c>. That is the original for views with the order preserving counter flag;
	/// for append and consume buffers it is listed as unsupported, because the declaration then differs.
	/// </para>
	/// </remarks>
	/// <param name="ungroupableViews">The views that other programs with the same declarations do not use as append or consume
	/// buffers, which are never grouped.</param>
	private void ResolveCounterBuffers(HashSet<int> ungroupableViews)
	{
		(List<(UsilInstruction Counter, List<UsilInstruction> Members)> groups, Dictionary<int, bool> groupable) = FindCounterGroups();
		bool[] increments = [.. groups.Select(g => g.Counter.InstructionType == UsilInstructionType.IncrementCounter)];
		int appendCount = 0;
		int consumeCount = 0;
		for (int g = 0; g < groups.Count; g++)
		{
			(UsilInstruction counter, List<UsilInstruction> members) = groups[g];
			int register = counter.SrcOperands[0].RegisterIndex;
			UsilResource view = Shader.Uavs[register];
			if (!groupable.GetValueOrDefault(register) || ungroupableViews.Contains(register))
			{
				Shader.Uavs[register] = view with { HasCounter = true };
				string reason = groupable.GetValueOrDefault(register)
					? "another phase of the hull shader uses the view other than as the same append or consume buffer"
					: $"the {(increments[g] ? "append" : "consume")} buffer's element index is used outside its own stores and loads";
				string text = string.Create(CultureInfo.InvariantCulture,
					$"{(increments[g] ? "imm_atomic_alloc" : "imm_atomic_consume")} u{register}: {reason}, so it is written as a RWStructuredBuffer counter");
				Shader.UnsupportedInstructions.Add(text);
				// The source says where the declaration differs from the original, like every untranslated instruction.
				UsilInstruction comment = new();
				comment.InstructionType = UsilInstructionType.Comment;
				UsilOperand commentOperand = new();
				commentOperand.OperandType = UsilOperandType.Comment;
				commentOperand.Comment = $" ERROR: not decompiled exactly: {text}";
				comment.DestOperand = commentOperand;
				Instructions.Insert(Instructions.IndexOf(counter), comment);
				continue;
			}
			bool append = increments[g];
			string local = append
				? string.Create(CultureInfo.InvariantCulture, $"append{appendCount++}")
				: string.Create(CultureInfo.InvariantCulture, $"consume{consumeCount++}");
			Shader.Uavs[register] = view with { CounterBufferKind = append ? UsilCounterBufferKind.Append : UsilCounterBufferKind.Consume };
			counter.InstructionType = append ? UsilInstructionType.AppendElement : UsilInstructionType.ConsumeStructured;
			counter.DestOperand = null;
			counter.ElementLocal = local;
			foreach (UsilInstruction member in members)
			{
				member.ElementLocal = local;
			}
			if (append)
			{
				UsilInstruction appendCall = new();
				appendCall.InstructionType = UsilInstructionType.AppendStructured;
				appendCall.SrcOperands.Add(new UsilOperand(counter.SrcOperands[0]));
				appendCall.ElementLocal = local;
				Instructions.Insert(Instructions.IndexOf(members[^1]) + 1, appendCall);
			}
		}
	}

	/// <summary>
	/// The counter instructions of a program, each with the stores or loads of its element, and whether each view's counter
	/// instructions can all become Append or Consume calls as far as the program shows.
	/// </summary>
	/// <param name="Groups">Each counter instruction of a structured view without the order preserving counter flag, with the
	/// members of its group, which are empty when it has none.</param>
	/// <param name="Groupable">Whether the program uses each view of <paramref name="Groups"/> only as an append or only as a
	/// consume buffer.</param>
	private sealed record class CounterGroups(List<(UsilInstruction Counter, List<UsilInstruction> Members)> Groups, Dictionary<int, bool> Groupable);

	/// <summary>
	/// Groups the counter instructions of the program with the stores or loads of their element, without changing the program.
	/// </summary>
	private CounterGroups FindCounterGroups()
	{
		Dictionary<int, bool> groupable = [];
		List<(UsilInstruction Counter, List<UsilInstruction> Members)> groups = [];
		List<UsilInstruction> counters = Instructions.Where(i => i.InstructionType is UsilInstructionType.IncrementCounter or UsilInstructionType.DecrementCounter).ToList();
		if (counters.Count == 0)
		{
			return new CounterGroups(groups, groupable);
		}
		UsilReachingDefinitions? definitions = UsilReachingDefinitions.Analyze(Instructions);
		foreach (UsilInstruction counter in counters)
		{
			int register = counter.SrcOperands[0].RegisterIndex;
			if (!Shader.Uavs.TryGetValue(register, out UsilResource? view) || view.Type != UsilResourceType.StructuredBuffer || view.HasCounter)
			{
				continue;
			}
			List<UsilInstruction>? members = definitions is null ? null : FindCounterGroup(counter, definitions);
			groups.Add((counter, members ?? []));
			groupable[register] = groupable.GetValueOrDefault(register, true) && members is { Count: > 0 };
		}

		// An append or consume buffer has no other accesses: every structured access of the view must belong to a group.
		HashSet<UsilInstruction> grouped = [.. groups.SelectMany(g => g.Members)];
		foreach (UsilInstruction instruction in Instructions)
		{
			if (instruction.InstructionType is UsilInstructionType.StoreStructured or UsilInstructionType.LoadResourceStructured or UsilInstructionType.AtomicOperation or UsilInstructionType.BufferInfo
				&& !grouped.Contains(instruction))
			{
				foreach (UsilOperand operand in instruction.SrcOperands.Where(o => o.OperandType == UsilOperandType.UavRegister))
				{
					if (groupable.ContainsKey(operand.RegisterIndex))
					{
						groupable[operand.RegisterIndex] = false;
					}
				}
			}
		}
		foreach (int register in groupable.Keys)
		{
			// A view is either appended to or consumed from.
			List<bool> kinds = groups.Where(g => g.Counter.SrcOperands[0].RegisterIndex == register).Select(g => g.Counter.InstructionType == UsilInstructionType.IncrementCounter).Distinct().ToList();
			if (kinds.Count != 1)
			{
				groupable[register] = false;
			}
		}
		return new CounterGroups(groups, groupable);
	}

	/// <summary>
	/// Finds the stores (after an allocation) or loads (after a consume) that use the counter's index, in the same block.
	/// </summary>
	/// <returns>The group, or null when the index is used by anything else.</returns>
	private List<UsilInstruction>? FindCounterGroup(UsilInstruction counter, UsilReachingDefinitions definitions)
	{
		UsilOperand? dest = counter.DestOperand;
		if (dest is not { OperandType: UsilOperandType.TempRegister, Mask.Length: 1 })
		{
			return null;
		}
		int counterIndex = Instructions.IndexOf(counter);
		int definition = UsilReachingDefinitions.GetDefinition(counterIndex, dest.Mask[0]);
		UsilInstructionType memberType = counter.InstructionType == UsilInstructionType.IncrementCounter ? UsilInstructionType.StoreStructured : UsilInstructionType.LoadResourceStructured;
		int view = counter.SrcOperands[0].RegisterIndex;

		List<UsilInstruction> members = [];
		HashSet<UsilOperand> memberIndices = new(ReferenceEqualityComparer.Instance);
		for (int i = counterIndex + 1; i < Instructions.Count; i++)
		{
			UsilInstruction instruction = Instructions[i];
			if (IsBlockBoundary(instruction.InstructionType))
			{
				break;
			}
			UsilOperand buffer = instruction.InstructionType == UsilInstructionType.LoadResourceStructured ? instruction.SrcOperands[2] : instruction.SrcOperands.FirstOrDefault() ?? new UsilOperand();
			UsilOperand? index = instruction.InstructionType == memberType ? instruction.SrcOperands[instruction.InstructionType == UsilInstructionType.StoreStructured ? 1 : 0] : null;
			if (instruction.InstructionType == memberType && buffer.OperandType == UsilOperandType.UavRegister && buffer.RegisterIndex == view
				&& index is { OperandType: UsilOperandType.TempRegister, Negative: false, AbsoluteValue: false, Mask.Length: 1 }
				&& definitions.Uses.TryGetValue(index, out HashSet<int>[]? reaching) && reaching[0].Count == 1 && reaching[0].Contains(definition))
			{
				members.Add(instruction);
				memberIndices.Add(index);
			}
		}
		if (members.Count == 0)
		{
			return null;
		}
		// Every read of the index must be a member's index.
		foreach ((UsilOperand operand, HashSet<int>[] lanes) in definitions.Uses)
		{
			if (lanes.Any(l => l.Contains(definition)) && !memberIndices.Contains(operand))
			{
				return null;
			}
		}
		return members;
	}

	private static bool IsBlockBoundary(UsilInstructionType type)
	{
		return type is UsilInstructionType.IfTrue or UsilInstructionType.IfFalse or UsilInstructionType.Else or UsilInstructionType.EndIf
			or UsilInstructionType.Loop or UsilInstructionType.EndLoop or UsilInstructionType.Break or UsilInstructionType.Continue
			or UsilInstructionType.Return or UsilInstructionType.Switch or UsilInstructionType.Case or UsilInstructionType.Default
			or UsilInstructionType.EndSwitch or UsilInstructionType.Discard;
	}

	/// <summary>
	/// Collects what the uses of typed views show about their component count, which decides their declaration, such as
	/// <c>RWTexture2D&lt;float&gt;</c> for one.
	/// </summary>
	/// <remarks>
	/// <para>
	/// DXBC declares every typed view with four return types. Atomics need a one-component integer view. A typed store
	/// writes four lanes and pads a value with fewer components by repeating its first one, so its lanes give the count. A
	/// load of the first lane is the common one-component case; a load of another lane only shows more than one.
	/// </para>
	/// <para>
	/// A constant whose components are all equal, such as the 0 of a clear, compiles to the same store for any component
	/// count, so it is only weak evidence (<see cref="UsilViewComponentEvidence.EqualConstants"/>). A shader program with
	/// nothing stronger declares one component, because views that only clears write are mostly one-component views. In a
	/// compute kernel, only stores and atomics decide here: the compute shader writer decides the views that a kernel only
	/// clears or loads from with the other kernels of the file, see <see cref="Compute.ComputeViewComponentConsensus"/>.
	/// </para>
	/// <para>
	/// This part adds what the program's uses show to <paramref name="evidence"/>; <see cref="ApplyTypedViewEvidence"/>
	/// declares the views once every program that shares the declarations has added its uses.
	/// </para>
	/// </remarks>
	private void CollectTypedViewEvidence(Dictionary<int, UsilViewComponents> evidence)
	{
		foreach (UsilInstruction instruction in Instructions)
		{
			switch (instruction.InstructionType)
			{
				case UsilInstructionType.LoadUavTyped:
					{
						// The view operand's mask holds the lane read into each destination lane.
						int[] lanes = instruction.SrcOperands[1].Mask;
						Vote(instruction.SrcOperands[1], new UsilViewComponents(UsilViewComponentEvidence.Loads, lanes.Length == 0 ? 1 : lanes.Max() + 1));
					}
					break;
				case UsilInstructionType.StoreUavTyped:
					Vote(instruction.SrcOperands[0], GetStoreEvidence(instruction.SrcOperands[2]));
					break;
				case UsilInstructionType.AtomicOperation:
					Vote(instruction.SrcOperands[0], new UsilViewComponents(UsilViewComponentEvidence.Stores, 1));
					break;
			}
		}

		void Vote(UsilOperand view, UsilViewComponents vote)
		{
			if (view.OperandType == UsilOperandType.UavRegister)
			{
				evidence[view.RegisterIndex] = UsilViewComponents.Combine(evidence.GetValueOrDefault(view.RegisterIndex), vote);
			}
		}
	}

	/// <summary>
	/// Declares the typed views of the program with the component count that <paramref name="evidence"/> shows, see
	/// <see cref="CollectTypedViewEvidence"/>.
	/// </summary>
	private void ApplyTypedViewEvidence(Dictionary<int, UsilViewComponents> evidence)
	{
		foreach (int register in Shader.Uavs.Keys.ToList())
		{
			UsilResource view = Shader.Uavs[register];
			if (!UsilTypedViews.IsTyped(view))
			{
				continue;
			}
			UsilViewComponents components = evidence.GetValueOrDefault(register);
			Shader.Uavs[register] = view with { ComponentEvidence = components };
			if (components.Evidence == UsilViewComponentEvidence.Stores || Shader.ShaderFunctionType != UShaderFunctionType.Compute)
			{
				UsilTypedViews.SetComponentCount(Shader, register, components.DeclaredCount);
			}
		}
	}

	/// <summary>
	/// What the value of a typed store shows about the component count of the view.
	/// </summary>
	private static UsilViewComponents GetStoreEvidence(UsilOperand value)
	{
		int[] lanes;
		if (value.IsImmediate)
		{
			if (value.GetValueCount() == 1)
			{
				return new UsilViewComponents(UsilViewComponentEvidence.EqualConstants, 1);
			}
			// Constants are compared by their bits, lane by lane.
			lanes = value.OperandType == UsilOperandType.ImmediateInt ? value.ImmInt : [.. value.ImmFloat.Select(BitConverter.SingleToInt32Bits)];
			if (lanes.Distinct().Count() == 1)
			{
				return new UsilViewComponents(UsilViewComponentEvidence.EqualConstants, 1);
			}
		}
		else
		{
			lanes = value.Mask;
		}
		return new UsilViewComponents(UsilViewComponentEvidence.Stores, UsilTypedViews.GetStoredComponentCount(lanes));
	}

	/// <summary>
	/// Declares the dwords of structured views and thread group memory as <c>int</c> when signed atomics change them, because
	/// InterlockedMax and InterlockedMin compare as the type of their destination.
	/// </summary>
	private void ResolveSignedElements()
	{
		foreach (UsilInstruction instruction in Instructions)
		{
			if (instruction.InstructionType != UsilInstructionType.AtomicOperation || !UsilInstructionKinds.IsSignedAtomic(instruction))
			{
				continue;
			}
			UsilOperand target = instruction.SrcOperands[0];
			if (target.OperandType == UsilOperandType.ThreadGroupMemory && Shader.ThreadGroupMemory.TryGetValue(target.RegisterIndex, out UsilThreadGroupMemory? memory))
			{
				Shader.ThreadGroupMemory[target.RegisterIndex] = memory with { SignedElements = true };
			}
			else if (target.OperandType == UsilOperandType.UavRegister && Shader.Uavs.TryGetValue(target.RegisterIndex, out UsilResource? view) && view.Type == UsilResourceType.StructuredBuffer)
			{
				Shader.Uavs[target.RegisterIndex] = view with { SignedElements = true };
			}
		}
	}

	/// <summary>
	/// The views that more than one of <paramref name="programs"/> use and that cannot be the same append or consume buffer
	/// in all of them.
	/// </summary>
	/// <remarks>
	/// Such a view is an append or consume buffer only when every program that uses it does so through Append or Consume
	/// groups alone (see <see cref="FindCounterGroups"/>), and all of them append or all of them consume.
	/// </remarks>
	private static HashSet<int> FindViewsThatAreNotCounterBuffersEverywhere(IReadOnlyList<DirectXProgramToUsil> programs)
	{
		List<HashSet<int>> usedViews = [.. programs.Select(p => p.FindUsedViews())];
		Dictionary<int, int> programCounts = [];
		foreach (int view in usedViews.SelectMany(v => v))
		{
			programCounts[view] = programCounts.GetValueOrDefault(view) + 1;
		}

		HashSet<int> result = [];
		Dictionary<int, UsilInstructionType> kinds = [];
		for (int i = 0; i < programs.Count; i++)
		{
			CounterGroups analysis = programs[i].FindCounterGroups();
			foreach (int view in usedViews[i].Where(v => programCounts[v] > 1))
			{
				if (!analysis.Groupable.GetValueOrDefault(view))
				{
					result.Add(view);
					continue;
				}
				UsilInstructionType kind = analysis.Groups.First(g => g.Counter.SrcOperands[0].RegisterIndex == view).Counter.InstructionType;
				if (kinds.TryGetValue(view, out UsilInstructionType other) && other != kind)
				{
					result.Add(view);
				}
				kinds[view] = kind;
			}
		}
		return result;
	}

	/// <summary>
	/// The registers of the views that the program's instructions use.
	/// </summary>
	private HashSet<int> FindUsedViews()
	{
		HashSet<int> views = [];
		foreach (UsilInstruction instruction in Instructions)
		{
			foreach (UsilOperand? operand in instruction.SrcOperands.Append(instruction.DestOperand))
			{
				if (operand is { OperandType: UsilOperandType.UavRegister })
				{
					views.Add(operand.RegisterIndex);
				}
			}
		}
		return views;
	}

	/// <summary>
	/// Gives every program the same declaration of each view: the counter one of them resolved, and signed elements when any
	/// of them changes the view with signed atomics.
	/// </summary>
	/// <remarks>
	/// The component count of typed views needs no merging, because it was already decided from the uses in all programs.
	/// </remarks>
	private static void ShareViewDeclarations(IReadOnlyList<DirectXProgramToUsil> programs)
	{
		Dictionary<int, UsilResource> shared = [];
		foreach (DirectXProgramToUsil program in programs)
		{
			foreach ((int register, UsilResource view) in program.Shader.Uavs)
			{
				shared[register] = shared.TryGetValue(register, out UsilResource? other)
					? other with
					{
						HasCounter = other.HasCounter || view.HasCounter,
						CounterBufferKind = other.CounterBufferKind != UsilCounterBufferKind.None ? other.CounterBufferKind : view.CounterBufferKind,
						SignedElements = other.SignedElements || view.SignedElements,
					}
					: view;
			}
		}
		foreach (DirectXProgramToUsil program in programs)
		{
			foreach (int register in program.Shader.Uavs.Keys.ToList())
			{
				program.Shader.Uavs[register] = shared[register];
			}
		}
	}
}
