using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;

/// <summary>
/// A binary made of the <see cref="SampleMethods"/> and the <see cref="BranchingMethods"/>, for one platform, together with everything that is known about it.
/// </summary>
/// <remarks>
/// It stands in for the runtime part: the image, the proven offsets, the helpers, the metadata slots and the addresses of the
/// methods. It has no unwind table, so it also stands in for <see cref="IMethodCodeReader"/>.
/// </remarks>
internal sealed class SampleBinary : INativeImage, IRuntimeLayout, IRuntimeHelpers, IMetadataSlots, IGameMethods, IMethodCodeReader
{
	private const ulong FirstMethod = 0x180001000;
	private const ulong FirstHelper = 0x180005000;
	private const ulong FirstSlot = 0x180010000;
	private const uint MethodSize = 0x100;
	private static readonly HelperRole[] Roles =
	[
		HelperRole.InitializeMetadata, HelperRole.InitializeClass, HelperRole.AllocateObject, HelperRole.WriteBarrier, HelperRole.ThrowNullReference,
		HelperRole.CheckNull, HelperRole.MemoryBarrier, HelperRole.AllocateArray, HelperRole.Box, HelperRole.Unbox, HelperRole.IsInstance, HelperRole.CastClass, HelperRole.Throw,
		HelperRole.ThrowIndexOutOfRange, HelperRole.ThrowInvalidCast, HelperRole.ThrowArrayTypeMismatch, HelperRole.CreateArrayTypeMismatch, HelperRole.IsAssignableFrom, HelperRole.ComputeNumber,
		HelperRole.ResolveInternalCall, HelperRole.InitializeMethodMetadata, HelperRole.PrepareClass, HelperRole.SetUpClass, HelperRole.PrepareMethod,
		HelperRole.CreateIndexOutOfRange, HelperRole.GetTypeObject, HelperRole.CompareExchange, HelperRole.GetClass,
		HelperRole.Rethrow, HelperRole.BeginCatch, HelperRole.EndCatch,
	];

	/// <summary>
	/// The position of <c>Unit.Tick</c> in the virtual table.
	/// </summary>
	public const int TickSlot = 4;

	private readonly Dictionary<(ManagedType, int), ManagedMethod> interfaceMethods = [];
	private readonly SampleGame game;
	private readonly Dictionary<ulong, byte[]> code = [];
	private readonly List<(ulong Address, ManagedMethod Method)> addresses = [];
	private readonly Dictionary<ulong, MetadataSlot> slots = [];
	private readonly Dictionary<object, ulong> slotAddresses = [];

	public NativePlatform Platform { get; }

	public ulong BaseAddress => 0x180000000;

	public CodeRange? UnwindTable => null;

	/// <summary>
	/// The number of the bit that says whether a class has a static constructor, or 0 as in new versions, which have none.
	/// </summary>
	public int HasConstructorBit { get; set; }

	/// <summary>
	/// The lists of metadata slots that methods can load. Most tests have none.
	/// </summary>
	public Dictionary<uint, ImmutableArray<ulong>> Lists { get; } = [];

	/// <summary>
	/// The exported function that stores a reference. Most tests have none.
	/// </summary>
	public ulong? StoreFunction { get; set; }

	/// <summary>
	/// The entries that generic methods have in the virtual table. Most tests have none.
	/// </summary>
	public Dictionary<ManagedMethod, int> GenericSlots { get; } = [];

	/// <summary>
	/// The one-byte variable that says whether a method has loaded its metadata.
	/// </summary>
	public ulong GuardFlag => FirstSlot + 0x1000;

	public SampleBinary(SampleGame game, NativePlatform platform)
	{
		this.game = game;
		Platform = platform;
		AddSlot(game.Unit, MetadataSlot.ForClass(game.Unit));
		AddSlot(game.Registry, MetadataSlot.ForClass(game.Registry));
		AddSlot("unit", MetadataSlot.ForString("unit"));
		AddSlot(game.Point, MetadataSlot.ForClass(game.Point));
		AddSlot(game.Int32, MetadataSlot.ForClass(game.Int32));
		AddSlot(game.Model.GetArrayType(game.Int32), MetadataSlot.ForClass(game.Model.GetArrayType(game.Int32)));
		AddSlot(game.Model.GetArrayType(game.Unit), MetadataSlot.ForClass(game.Model.GetArrayType(game.Unit)));
		AddSlot(game.FindType("Mode"), MetadataSlot.ForClass(game.FindType("Mode")));
		// Every method gets its address first, because methods call each other.
		foreach (SampleMethod sample in SampleMethods.GetAll(game))
		{
			addresses.Add((FirstMethod + (ulong)addresses.Count * MethodSize, sample.Method));
		}
		ImmutableArray<BranchingMethod> branching = BranchingMethods.GetAll(game);
		foreach (BranchingMethod sample in branching)
		{
			addresses.Add((FirstMethod + (ulong)addresses.Count * MethodSize, sample.Sample.Method));
		}
		foreach (SampleMethod sample in SampleMethods.GetAll(game))
		{
			AddCode(sample.Method, sample.Assemble);
		}
		foreach (BranchingMethod sample in branching)
		{
			AddCode(sample.Sample.Method, sample.Assemble);
		}
	}

	/// <summary>
	/// Gives another method an address and code that only returns, so that a method can call it.
	/// </summary>
	public void AddMethod(ManagedMethod method)
	{
		ulong address = FirstMethod + (ulong)addresses.Count * MethodSize;
		addresses.Add((address, method));
		code.Add(address, Platform is NativePlatform.Arm64 ? [0xC0, 0x03, 0x5F, 0xD6] : [0xC3]);
	}

	/// <summary>
	/// Adds a slot for a type that is not its class.
	/// </summary>
	/// <returns>The address of the slot.</returns>
	public ulong AddTypeSlot(ManagedType type)
	{
		MetadataSlot slot = MetadataSlot.ForType(type);
		AddSlot(slot, slot);
		return GetSlot(slot);
	}

	/// <summary>
	/// The address of the slot that holds a type or a string.
	/// </summary>
	public ulong GetSlot(object content)
	{
		return slotAddresses[content];
	}

	/// <summary>
	/// The address of a helper.
	/// </summary>
	public ulong GetHelper(HelperRole role)
	{
		return FirstHelper + (ulong)Array.IndexOf(Roles, role) * MethodSize;
	}

	public bool TryRead(ulong address, Span<byte> destination)
	{
		foreach ((ulong start, byte[] bytes) in code)
		{
			if (address >= start && address + (ulong)destination.Length <= start + (ulong)bytes.Length)
			{
				bytes.AsSpan((int)(address - start), destination.Length).CopyTo(destination);
				return true;
			}
		}
		return false;
	}

	public bool IsExecutable(ulong address)
	{
		return address >= FirstMethod && address < FirstSlot;
	}

	public bool IsReadOnly(ulong address, int length)
	{
		return IsExecutable(address) && IsExecutable(address + (ulong)length - 1);
	}

	public RuntimeOffsetStatus GetStatus(RuntimeOffset offset)
	{
		return TryGet(offset, out _) ? RuntimeOffsetStatus.Proven : RuntimeOffsetStatus.Unproven;
	}

	public bool TryGet(RuntimeOffset offset, out int value)
	{
		value = offset switch
		{
			RuntimeOffset.ClassStaticFields => 184,
			RuntimeOffset.ClassRuntimeGenericContext => 192,
			RuntimeOffset.MethodVirtualPointer => 8,
			RuntimeOffset.MethodClass => 32,
			RuntimeOffset.MethodSlot => 80,
			RuntimeOffset.MethodRuntimeGenericContext => 56,
			RuntimeOffset.ClassConstructorFinished => 224,
			RuntimeOffset.ClassHasConstructor => HasConstructorBit,
			RuntimeOffset.ClassInterfaceOffsets => 176,
			RuntimeOffset.ClassVirtualTable => 312,
			RuntimeOffset.VirtualEntryMethod => 8,
			RuntimeOffset.VirtualEntrySize => 16,
			RuntimeOffset.ClassType => 32,
			RuntimeOffset.ClassElementClass => 64,
			RuntimeOffset.ClassTypeHierarchy => 200,
			RuntimeOffset.ClassTypeHierarchyDepth => 304,
			RuntimeOffset.ArrayLength => 24,
			RuntimeOffset.ArrayFirstElement => 32,
			RuntimeOffset.StringLength => 16,
			RuntimeOffset.StringFirstCharacter => 20,
			_ => 0,
		};
		return value != 0 || offset is RuntimeOffset.ObjectClass or RuntimeOffset.VirtualEntryPointer or RuntimeOffset.MethodPointer;
	}

	RuntimeHelper? IRuntimeHelpers.Find(ulong address)
	{
		return Roles.Where(r => GetHelper(r) == address)
			.Select(r => new RuntimeHelper(address, r, ThrowBlocks.IsThrow(r) || r is HelperRole.Rethrow, r is HelperRole.ComputeNumber ? new NativeNumberFunction(NumberFunction.Power, 32) : null))
			.FirstOrDefault();
	}

	public IReadOnlyList<RuntimeHelper> GetAll(HelperRole role)
	{
		return Roles.Contains(role) ? [((IRuntimeHelpers)this).Find(GetHelper(role))!] : [];
	}

	public ImmutableArray<ulong>? FindList(uint number)
	{
		return Lists.TryGetValue(number, out ImmutableArray<ulong> list) ? list : null;
	}

	MetadataSlot? IMetadataSlots.Find(ulong address)
	{
		return slots.GetValueOrDefault(address);
	}

	/// <summary>
	/// The methods that have no body in their source.
	/// </summary>
	public HashSet<ManagedMethod> EngineMethods { get; } = [];

	/// <inheritdoc/>
	public bool HasManagedCode(ManagedMethod method)
	{
		return !EngineMethods.Contains(method);
	}

	public ulong? GetAddress(ManagedMethod method)
	{
		foreach ((ulong address, ManagedMethod owner) in addresses)
		{
			if (owner == method)
			{
				return address;
			}
		}
		return null;
	}

	public ImmutableArray<ManagedMethod> GetOwners(ulong address)
	{
		return [.. addresses.Where(a => a.Address == address).Select(a => a.Method)];
	}

	public GenericInstances? FindInstances(ManagedMethod method)
	{
		return null;
	}

	public ManagedMethod? FindVirtualMethod(ManagedType type, int slot)
	{
		return slot == TickSlot && type.Definition is { Name.Value: "Unit" } unit ? game.Model.GetManagedMethod(unit.Methods.Single(m => m.Name == "Tick")) : null;
	}

	public int? FindSlot(ManagedMethod method)
	{
		return GenericSlots.TryGetValue(method, out int slot) ? slot : null;
	}

	/// <summary>
	/// Adds a slot for a class.
	/// </summary>
	public void AddClassSlot(ManagedType type)
	{
		AddSlot(type, MetadataSlot.ForClass(type));
	}

	/// <summary>
	/// Adds a slot for a method.
	/// </summary>
	public void AddMethodSlot(ManagedMethod method)
	{
		AddSlot(method, MetadataSlot.ForMethod(method));
	}

	public ManagedMethod? FindInterfaceMethod(ManagedType interfaceType, int slot)
	{
		return interfaceMethods.GetValueOrDefault((interfaceType, slot));
	}

	/// <summary>
	/// Adds a slot for an interface, and one of its methods.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="slot">Its position in the interface.</param>
	public void AddInterfaceMethod(ManagedMethod method, int slot)
	{
		if (!slotAddresses.ContainsKey(method.Owner))
		{
			AddSlot(method.Owner, MetadataSlot.ForClass(method.Owner));
		}
		interfaceMethods.Add((method.Owner, slot), method);
	}

	public MethodCode Read(ulong address)
	{
		if (!code.TryGetValue(address, out byte[]? bytes))
		{
			throw new StubException(StubReason.NoNativeCode);
		}
		return new MethodCode(address, [new CodeRange(address, (uint)bytes.Length)], [[.. bytes]], true);
	}

	private void AddCode(ManagedMethod method, Action<Assembler, SampleBinary> assemble)
	{
		ulong address = GetAddress(method)!.Value;
		Assembler assembler = new(64);
		assemble(assembler, this);
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), address);
		code.Add(address, stream.ToArray());
	}

	private void AddSlot(object content, MetadataSlot slot)
	{
		ulong address = FirstSlot + (ulong)slots.Count * 8;
		slots.Add(address, slot);
		slotAddresses.Add(content, address);
	}
}
