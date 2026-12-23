using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// What both calling conventions have in common: the order in which IL2CPP passes things, and the reasons why a method has no placement.
/// </summary>
/// <remarks>
/// IL2CPP writes a method as a C++ function. It takes <c>this</c>, the arguments and at last the <c>MethodInfo*</c>. A structure is a C++
/// structure without constructors and is passed by value, and the platform decides what that means.
/// </remarks>
internal abstract class CallingConventionBase : ICallingConvention
{
	/// <summary>
	/// The size of a register and of a place on the stack.
	/// </summary>
	protected const int WordSize = 8;

	/// <summary>
	/// How many methods keep their placement. Without that, a large game would have hundreds of thousands.
	/// </summary>
	private const int MaximumPlacements = 16384;

	private readonly RecentAnswers<ManagedMethod, MethodPlacement> placements = new(MaximumPlacements);
	private readonly ITypeLayout layout;
	private readonly Func<ManagedMethod, bool> usesFullySharedCode;

	/// <inheritdoc/>
	public virtual RegisterFile Registers => RegisterFile.X64;

	/// <inheritdoc/>
	public abstract int ShadowSpace { get; }

	/// <param name="layout">The sizes and leaves of structures.</param>
	/// <param name="usesFullySharedCode">
	/// Whether the code of a method is made for all types at once. Such code takes values of unknown size by their address.
	/// </param>
	protected CallingConventionBase(ITypeLayout layout, Func<ManagedMethod, bool> usesFullySharedCode)
	{
		this.layout = layout;
		this.usesFullySharedCode = usesFullySharedCode;
	}

	/// <inheritdoc/>
	public MethodPlacement GetPlacement(ManagedMethod method)
	{
		if (!placements.TryGet(method, out MethodPlacement? placement))
		{
			bool isOpen = method.Owner.HasGenericParameters || method.GenericArguments.Any(a => a.HasGenericParameters)
				|| method.GenericArguments.Length != method.Definition.GenericParameters.Count;
			if (isOpen || usesFullySharedCode(method))
			{
				throw new StubException(StubReason.GenericCode, method.ToString());
			}
			placement = placements.Add(method, Place(method));
		}
		return placement;
	}

	/// <inheritdoc/>
	public abstract bool IsPreserved(NativeRegister register);

	/// <inheritdoc/>
	public virtual bool IsLowerHalfPreserved(NativeRegister register)
	{
		return false;
	}

	/// <summary>
	/// Places the arguments and the return value of a method.
	/// </summary>
	/// <exception cref="StubException">The layout of a structure is not known.</exception>
	protected abstract MethodPlacement Place(ManagedMethod method);

	/// <summary>
	/// The size of a type that is not void.
	/// </summary>
	/// <exception cref="StubException">It is not known.</exception>
	protected int GetSize(ManagedType type)
	{
		return layout.GetSize(type) ?? throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
	}

	/// <summary>
	/// The leaves of a structure.
	/// </summary>
	/// <exception cref="StubException">They are not known.</exception>
	protected ImmutableArray<LayoutLeaf> GetLeaves(ManagedType type)
	{
		return layout.GetLeaves(type) ?? throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
	}
}
