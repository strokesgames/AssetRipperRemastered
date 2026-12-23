using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// The calling convention for ARM64, which Linux and Android use without changes.
/// </summary>
/// <remarks>
/// <para>
/// General and vector registers are used up independently of each other, eight of each. A structure of one to four floating-point numbers of the same
/// size, and nothing else, goes to a vector register for each of them. Any other structure of up to 16 bytes is split into words of
/// eight bytes for general registers. If there are not enough registers left, the whole structure goes to the stack, and no later
/// argument of the kind gets a register. The caller copies a larger structure and passes the address of the copy.
/// </para>
/// <para>
/// A return value uses the same registers as a first argument would. The address of the memory for a large one comes in <c>x8</c>, and
/// the callee does not give it back.
/// </para>
/// <para>
/// IL2CPP declares a structure with an explicit size as a union with an array of bytes, which is no structure of floating-point numbers
/// any more. Nothing in the binary says so, therefore such a structure is not placed if it makes a difference.
/// </para>
/// </remarks>
internal sealed class Arm64CallingConvention : CallingConventionBase
{
	private const int RegisterCount = 8;
	private const int MaximumRegisterSize = 16;
	private const int MaximumFloatCount = 4;
	private const int FirstPreserved = 19;
	private const int LastPreserved = 29;
	private const int FirstHalfPreserved = 8;
	private const int LastHalfPreserved = 15;

	/// <summary>
	/// The register with the address of the memory for a large return value.
	/// </summary>
	private static readonly NativeRegister ReturnBuffer = NativeRegister.General(8);

	private readonly ManagedModel model;

	/// <inheritdoc/>
	public override RegisterFile Registers => RegisterFile.Arm64;

	/// <inheritdoc/>
	public override int ShadowSpace => 0;

	public Arm64CallingConvention(ManagedModel model, ITypeLayout layout, Func<ManagedMethod, bool> usesFullySharedCode)
		: base(layout, usesFullySharedCode)
	{
		this.model = model;
	}

	/// <inheritdoc/>
	public override bool IsPreserved(NativeRegister register)
	{
		return register is { Kind: NativeRegisterKind.General, Index: >= FirstPreserved and <= LastPreserved } || register == Registers.StackPointer;
	}

	/// <inheritdoc/>
	public override bool IsLowerHalfPreserved(NativeRegister register)
	{
		return register is { Kind: NativeRegisterKind.Vector, Index: >= FirstHalfPreserved and <= LastHalfPreserved };
	}

	/// <inheritdoc/>
	protected override MethodPlacement Place(ManagedMethod method)
	{
		ImmutableArray<PlacedPiece> returnPieces = [];
		NativeLocation? returnBuffer = null;
		if (method.ReturnType.Kind is not ManagedTypeKind.Void)
		{
			ArgumentPlacement returned = PlaceArgument(method.ReturnType, new Position());
			returnPieces = returned.IsIndirect ? [] : returned.Pieces;
			returnBuffer = returned.IsIndirect ? NativeLocation.InRegister(ReturnBuffer) : null;
		}
		Position position = new();
		ImmutableArray<ArgumentPlacement> arguments = [.. method.ArgumentTypes.Select(t => PlaceArgument(t, position))];
		return new MethodPlacement(arguments, position.NextGeneral(), returnPieces, returnBuffer, false, false);
	}

	private ArgumentPlacement PlaceArgument(ManagedType type, Position position)
	{
		int size = GetSize(type);
		if (type.Kind is not ManagedTypeKind.Struct)
		{
			return new ArgumentPlacement(type, [new PlacedPiece(type.Kind is ManagedTypeKind.Float ? position.NextVector() : position.NextGeneral(), 0, size)], false);
		}
		if (FindFloats(type, size) is { } floats)
		{
			NativeLocation? start = position.TakeVectors(floats.Length, size);
			return new ArgumentPlacement(type, [.. floats.Select((leaf, i) => new PlacedPiece(
				start is { } onStack ? NativeLocation.OnStack(onStack.StackOffset + leaf.Offset) : position.GetTakenVector(floats.Length, i), leaf.Offset, leaf.Size))], false);
		}
		if (size > MaximumRegisterSize)
		{
			return new ArgumentPlacement(type, [new PlacedPiece(position.NextGeneral(), 0, WordSize)], true);
		}
		ImmutableArray<int> words = FindWords(type, size);
		ImmutableArray<NativeLocation> locations = position.TakeGenerals(words.Length);
		return new ArgumentPlacement(type, [.. words.Select((length, i) => new PlacedPiece(locations[i], i * WordSize, length))], false);
	}

	/// <summary>
	/// The numbers of a structure that has nothing but up to four floating-point numbers of the same size, or null for any other one.
	/// </summary>
	/// <exception cref="StubException">The layout is not known, or the C++ declaration may differ from what it looks like.</exception>
	private ImmutableArray<LayoutLeaf>? FindFloats(ManagedType type, int size)
	{
		if (size > MaximumFloatCount * WordSize)
		{
			return null;
		}
		ImmutableArray<LayoutLeaf> leaves = GetLeaves(type);
		if (leaves.IsEmpty || leaves.Any(l => l.Type.Kind is not ManagedTypeKind.Float || l.Size != leaves[0].Size))
		{
			return null;
		}
		return !HasPlainDeclaration(type) ? throw new StubException(StubReason.UnknownTypeLayout, type.ToString())
			: leaves.Length <= MaximumFloatCount ? [.. leaves.OrderBy(l => l.Offset)]
			: null;
	}

	/// <summary>
	/// The number of bytes in each word of a small structure, without padding at its end.
	/// </summary>
	/// <exception cref="StubException">The layout is not known.</exception>
	private ImmutableArray<int> FindWords(ManagedType type, int size)
	{
		ImmutableArray<LayoutLeaf> leaves = GetLeaves(type);
		// A structure without fields holds one byte.
		if (leaves.IsEmpty)
		{
			return [1];
		}
		ImmutableArray<int>.Builder result = ImmutableArray.CreateBuilder<int>();
		for (int start = 0; start < size; start += WordSize)
		{
			LayoutLeaf[] inWord = [.. leaves.Where(l => l.Offset >= start && l.Offset < start + WordSize)];
			if (inWord.Length == 0)
			{
				throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
			}
			result.Add(inWord.Max(l => l.Offset + l.Size) - start);
		}
		return result.ToImmutable();
	}

	/// <summary>
	/// Whether a structure and all structures in it are declared as nothing but their fields.
	/// </summary>
	private bool HasPlainDeclaration(ManagedType type)
	{
		return type.Kind is not ManagedTypeKind.Struct
			|| (!type.HasExplicitLayout
				&& type.Definition!.ClassLayout is null
				&& type.Definition.Fields.Where(f => !f.IsStatic).All(f => HasPlainDeclaration(model.GetManagedField(type, f).Type)));
	}

	/// <summary>
	/// The registers and the stack that the arguments so far have used up.
	/// </summary>
	private sealed class Position
	{
		private int general;
		private int vector;
		private int stack;

		public NativeLocation NextGeneral()
		{
			return general < RegisterCount ? NativeLocation.InRegister(NativeRegister.General(general++)) : TakeStack(WordSize);
		}

		public NativeLocation NextVector()
		{
			return vector < RegisterCount ? NativeLocation.InRegister(NativeRegister.Vector(vector++)) : TakeStack(WordSize);
		}

		/// <summary>
		/// Takes a vector register for each number of a structure, or a place on the stack for all of it.
		/// </summary>
		/// <returns>The place on the stack, or null if there are enough registers.</returns>
		public NativeLocation? TakeVectors(int count, int size)
		{
			if (vector + count <= RegisterCount)
			{
				vector += count;
				return null;
			}
			vector = RegisterCount;
			return TakeStack(size);
		}

		/// <summary>
		/// One of the registers that <see cref="TakeVectors"/> has just taken.
		/// </summary>
		public NativeLocation GetTakenVector(int count, int index)
		{
			return NativeLocation.InRegister(NativeRegister.Vector(vector - count + index));
		}

		/// <summary>
		/// Takes a place for each word of a structure, all in registers or all on the stack.
		/// </summary>
		public ImmutableArray<NativeLocation> TakeGenerals(int count)
		{
			if (general + count > RegisterCount)
			{
				general = RegisterCount;
			}
			return [.. Enumerable.Range(0, count).Select(_ => NextGeneral())];
		}

		private NativeLocation TakeStack(int size)
		{
			int offset = stack;
			stack += (size + WordSize - 1) / WordSize * WordSize;
			return NativeLocation.OnStack(offset);
		}
	}
}
