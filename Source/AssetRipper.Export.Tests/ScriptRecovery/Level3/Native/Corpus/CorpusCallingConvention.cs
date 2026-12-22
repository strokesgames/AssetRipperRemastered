using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Corpus;

/// <summary>
/// Both calling conventions, structures included.
/// </summary>
internal sealed class CorpusCallingConvention : ICallingConvention
{
	private const int SlotSize = 8;
	private static readonly Register[] WindowsIntegers = [Register.RCX, Register.RDX, Register.R8, Register.R9];
	private static readonly Register[] SystemVIntegers = [Register.RDI, Register.RSI, Register.RDX, Register.RCX, Register.R8, Register.R9];
	private readonly SampleCallingConvention simple;
	private readonly ITypeLayout types;
	private readonly bool isWindows;

	public int ShadowSpace => simple.ShadowSpace;

	public CorpusCallingConvention(NativePlatform platform, ITypeLayout types)
	{
		simple = new SampleCallingConvention(platform);
		isWindows = platform is NativePlatform.Windows;
		this.types = types;
	}

	public bool IsPreserved(Register register)
	{
		return simple.IsPreserved(register);
	}

	public MethodPlacement GetPlacement(ManagedMethod method)
	{
		Allocator allocator = new(isWindows, SlotSize + ShadowSpace);
		bool isStructureReturned = method.ReturnType.Kind is ManagedTypeKind.Struct;
		ImmutableArray<PlacedPiece> returnPieces = GetReturnPieces(method.ReturnType);
		NativeLocation? returnBuffer = isStructureReturned && returnPieces.IsEmpty ? allocator.Next(false) : null;
		ImmutableArray<ArgumentPlacement> arguments = [.. method.ArgumentTypes.Select(t => Place(t, allocator))];
		return new MethodPlacement(arguments, allocator.Next(false), returnPieces, returnBuffer, !isWindows);
	}

	private ArgumentPlacement Place(ManagedType type, Allocator allocator)
	{
		int size = GetSize(type);
		if (type.Kind is not ManagedTypeKind.Struct)
		{
			return new ArgumentPlacement(type, [new PlacedPiece(allocator.Next(type.Kind is ManagedTypeKind.Float), 0, size)], false);
		}
		if (isWindows)
		{
			bool isIndirect = size is not (1 or 2 or 4 or 8);
			return new ArgumentPlacement(type, [new PlacedPiece(allocator.Next(false), 0, isIndirect ? SlotSize : size)], isIndirect);
		}
		return new ArgumentPlacement(type, allocator.NextStructure(size, size > 16 ? [] : Classify(type, size)), false);
	}

	private ImmutableArray<PlacedPiece> GetReturnPieces(ManagedType type)
	{
		if (type.Kind is ManagedTypeKind.Void)
		{
			return [];
		}
		int size = GetSize(type);
		if (type.Kind is not ManagedTypeKind.Struct)
		{
			return [new PlacedPiece(NativeLocation.InRegister(type.Kind is ManagedTypeKind.Float ? Register.XMM0 : Register.RAX), 0, size)];
		}
		if (isWindows)
		{
			return size is 1 or 2 or 4 or 8 ? [new PlacedPiece(NativeLocation.InRegister(Register.RAX), 0, size)] : [];
		}
		if (size > 16)
		{
			return [];
		}
		ImmutableArray<PlacedPiece>.Builder pieces = ImmutableArray.CreateBuilder<PlacedPiece>();
		Queue<Register> integers = new([Register.RAX, Register.RDX]);
		Queue<Register> floats = new([Register.XMM0, Register.XMM1]);
		ImmutableArray<bool> classes = Classify(type, size);
		for (int i = 0; i < classes.Length; i++)
		{
			Register register = (classes[i] ? floats : integers).Dequeue();
			pieces.Add(new PlacedPiece(NativeLocation.InRegister(register), i * SlotSize, int.Min(SlotSize, size - i * SlotSize)));
		}
		return pieces.ToImmutable();
	}

	/// <summary>
	/// For each eight bytes of a structure, whether they only hold floating-point numbers.
	/// </summary>
	private ImmutableArray<bool> Classify(ManagedType type, int size)
	{
		ImmutableArray<LayoutLeaf> leaves = types.GetLeaves(type)!.Value;
		return [.. Enumerable.Range(0, (size + SlotSize - 1) / SlotSize).Select(i => leaves.Where(l => l.Offset / SlotSize == i).All(l => l.Type.Kind is ManagedTypeKind.Float))];
	}

	private int GetSize(ManagedType type)
	{
		return type.Kind is ManagedTypeKind.GenericParameter
			? throw new StubException(StubReason.GenericCode)
			: types.GetSize(type) ?? throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
	}

	/// <summary>
	/// Hands out registers and stack slots in the order of the arguments.
	/// </summary>
	private sealed class Allocator(bool isWindows, int stack)
	{
		private int integers;
		private int floats;
		private int stack = stack;

		public NativeLocation Next(bool isFloat)
		{
			int position = isWindows ? integers + floats : isFloat ? floats : integers;
			if (isFloat)
			{
				floats++;
			}
			else
			{
				integers++;
			}
			Register[] registers = isWindows ? WindowsIntegers : SystemVIntegers;
			if (position < (isFloat && !isWindows ? 8 : registers.Length))
			{
				return NativeLocation.InRegister(isFloat ? Register.XMM0 + position : registers[position]);
			}
			stack += SlotSize;
			return NativeLocation.OnStack(stack - SlotSize);
		}

		/// <summary>
		/// A structure is either completely in registers or completely on the stack.
		/// </summary>
		public ImmutableArray<PlacedPiece> NextStructure(int size, ImmutableArray<bool> classes)
		{
			int floatCount = classes.Count(c => c);
			bool fits = !classes.IsEmpty && floats + floatCount <= 8 && integers + classes.Length - floatCount <= SystemVIntegers.Length;
			ImmutableArray<PlacedPiece>.Builder pieces = ImmutableArray.CreateBuilder<PlacedPiece>();
			for (int offset = 0; offset < size; offset += SlotSize)
			{
				NativeLocation location;
				if (fits)
				{
					location = Next(classes[offset / SlotSize]);
				}
				else
				{
					location = NativeLocation.OnStack(stack);
					stack += SlotSize;
				}
				pieces.Add(new PlacedPiece(location, offset, int.Min(SlotSize, size - offset)));
			}
			return pieces.ToImmutable();
		}
	}
}
