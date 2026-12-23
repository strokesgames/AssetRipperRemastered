using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// The System V calling convention for x86-64, which Linux and Android use.
/// </summary>
/// <remarks>
/// <para>
/// General and vector registers are used up independently of each other. A structure of up to 16 bytes is split into words of eight
/// bytes. A word that holds only floating-point numbers goes to a vector register and any other one to a general register. If there are not
/// enough registers left for all words, the whole structure goes to the stack. A larger structure is always copied to the stack.
/// </para>
/// <para>
/// IL2CPP declares a structure with an explicit size as a union with an array of bytes, which makes all of its words integers. Nothing in
/// the binary says so, therefore such a structure is not placed if it is small enough for registers.
/// </para>
/// </remarks>
internal sealed class SystemVCallingConvention : CallingConventionBase
{
	private const int MaximumRegisterSize = 16;
	private const int VectorRegisterCount = 8;
	private static readonly ImmutableArray<NativeRegister> GeneralRegisters = [Register.RDI, Register.RSI, Register.RDX, Register.RCX, Register.R8, Register.R9];
	private static readonly HashSet<NativeRegister> PreservedRegisters = [Register.RBX, Register.RBP, Register.RSP, Register.R12, Register.R13, Register.R14, Register.R15];

	private readonly ManagedModel model;

	/// <inheritdoc/>
	public override int ShadowSpace => 0;

	public SystemVCallingConvention(ManagedModel model, ITypeLayout layout, Func<ManagedMethod, bool> usesFullySharedCode)
		: base(layout, usesFullySharedCode)
	{
		this.model = model;
	}

	/// <inheritdoc/>
	public override bool IsPreserved(NativeRegister register)
	{
		return PreservedRegisters.Contains(register);
	}

	/// <inheritdoc/>
	protected override MethodPlacement Place(ManagedMethod method)
	{
		Position position = new();
		(ImmutableArray<PlacedPiece> returnPieces, bool usesReturnBuffer) = PlaceReturn(method.ReturnType);
		NativeLocation? returnBuffer = usesReturnBuffer ? position.NextGeneral() : null;
		ImmutableArray<ArgumentPlacement> arguments = [.. method.ArgumentTypes.Select(t => new ArgumentPlacement(t, PlaceArgument(t, position), false))];
		return new MethodPlacement(arguments, position.NextGeneral(), returnPieces, returnBuffer, true);
	}

	private (ImmutableArray<PlacedPiece> Pieces, bool UsesBuffer) PlaceReturn(ManagedType type)
	{
		switch (type.Kind)
		{
			case ManagedTypeKind.Void:
				return ([], false);
			case ManagedTypeKind.Struct:
				int size = GetSize(type);
				if (size > MaximumRegisterSize)
				{
					return ([], true);
				}
				int general = 0;
				int vector = 0;
				ImmutableArray<PlacedPiece>.Builder pieces = ImmutableArray.CreateBuilder<PlacedPiece>();
				foreach (Word word in Classify(type, size))
				{
					Register register = word.IsFloat ? Register.XMM0 + vector++ : general++ == 0 ? Register.RAX : Register.RDX;
					pieces.Add(new PlacedPiece(NativeLocation.InRegister(register), pieces.Count * WordSize, word.Size));
				}
				return (pieces.ToImmutable(), false);
			default:
				Register single = type.Kind is ManagedTypeKind.Float ? Register.XMM0 : Register.RAX;
				return ([new PlacedPiece(NativeLocation.InRegister(single), 0, GetSize(type))], false);
		}
	}

	private ImmutableArray<PlacedPiece> PlaceArgument(ManagedType type, Position position)
	{
		int size = GetSize(type);
		if (type.Kind is not ManagedTypeKind.Struct)
		{
			return [new PlacedPiece(type.Kind is ManagedTypeKind.Float ? position.NextVector() : position.NextGeneral(), 0, size)];
		}
		if (size <= MaximumRegisterSize)
		{
			ImmutableArray<Word> words = Classify(type, size);
			if (position.HasRegisters(words.Count(w => !w.IsFloat), words.Count(w => w.IsFloat)))
			{
				return [.. words.Select((word, i) => new PlacedPiece(word.IsFloat ? position.NextVector() : position.NextGeneral(), i * WordSize, word.Size))];
			}
		}
		int wordCount = (size + WordSize - 1) / WordSize;
		return [.. Enumerable.Range(0, wordCount).Select(i => new PlacedPiece(position.NextStack(), i * WordSize, int.Min(WordSize, size - i * WordSize)))];
	}

	/// <summary>
	/// Finds out what is in each word of a small structure.
	/// </summary>
	/// <exception cref="StubException">The layout is not known, or the C++ declaration may differ from what it looks like.</exception>
	private ImmutableArray<Word> Classify(ManagedType type, int size)
	{
		if (!HasPlainDeclaration(type))
		{
			throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
		}
		ImmutableArray<LayoutLeaf> leaves = GetLeaves(type);
		// A structure without fields holds one byte.
		if (leaves.IsEmpty)
		{
			return [new Word(false, 1)];
		}
		ImmutableArray<Word>.Builder result = ImmutableArray.CreateBuilder<Word>();
		for (int start = 0; start < size; start += WordSize)
		{
			LayoutLeaf[] inWord = [.. leaves.Where(l => l.Offset >= start && l.Offset < start + WordSize)];
			if (inWord.Length == 0)
			{
				throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
			}
			// Padding at the end is not passed.
			result.Add(new Word(inWord.All(l => l.Type.Kind is ManagedTypeKind.Float), inWord[^1].Offset + inWord[^1].Size - start));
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
	/// Eight bytes of a structure.
	/// </summary>
	/// <param name="IsFloat">Whether the word goes to a vector register.</param>
	/// <param name="Size">The number of bytes up to the end of the last field in the word.</param>
	private readonly record struct Word(bool IsFloat, int Size);

	/// <summary>
	/// The registers and the stack that the arguments so far have used up.
	/// </summary>
	private sealed class Position
	{
		private int general;
		private int vector;
		private int stack = WordSize;

		public bool HasRegisters(int generalCount, int vectorCount)
		{
			return general + generalCount <= GeneralRegisters.Length && vector + vectorCount <= VectorRegisterCount;
		}

		public NativeLocation NextGeneral()
		{
			return general < GeneralRegisters.Length ? NativeLocation.InRegister(GeneralRegisters[general++]) : NextStack();
		}

		public NativeLocation NextVector()
		{
			return vector < VectorRegisterCount ? NativeLocation.InRegister(Register.XMM0 + vector++) : NextStack();
		}

		public NativeLocation NextStack()
		{
			stack += WordSize;
			return NativeLocation.OnStack(stack - WordSize);
		}
	}
}
