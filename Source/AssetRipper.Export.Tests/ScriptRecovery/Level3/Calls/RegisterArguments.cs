using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;

/// <summary>
/// The registers at a call. A register that the test does not set is undefined.
/// </summary>
internal sealed class RegisterArguments : ICallArguments
{
	private readonly TermFactory terms;
	private readonly Dictionary<NativeRegister, Term> registers = [];
	private readonly HashSet<ManagedType> unknownTypes = [];

	public RegisterArguments(TermFactory terms)
	{
		this.terms = terms;
	}

	/// <summary>
	/// Sets a register. The bits above a narrow value are undefined.
	/// </summary>
	public RegisterArguments Set(NativeRegister register, Term value)
	{
		registers[register] = value;
		return this;
	}

	/// <summary>
	/// Makes it impossible to read arguments of a type.
	/// </summary>
	public RegisterArguments Hide(ManagedType type)
	{
		unknownTypes.Add(type);
		return this;
	}

	public ImmutableArray<Term>? Read(MethodPlacement placement)
	{
		if (placement.Arguments.FirstOrDefault(a => unknownTypes.Contains(a.Type)) is { Type: { } type })
		{
			throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
		}
		ImmutableArray<Term> values = [.. placement.Arguments.Select(a => Read(a.Pieces[0].Location.Register, a.Type.Width))];
		// The address of a location with one type is certainly not that of a location with another type.
		return values.Zip(placement.Arguments).Any(p => p.Second.Type.Kind is ManagedTypeKind.ByReference && p.First.Type is { Kind: ManagedTypeKind.ByReference } type && type != p.Second.Type) ? null : values;
	}

	public Term ReadMethodInfo(MethodPlacement placement)
	{
		return Read(placement.MethodInfo.Register, 64);
	}

	public ManagedType? FindBox(Term address)
	{
		return null;
	}

	private Term Read(NativeRegister register, int width)
	{
		return registers.TryGetValue(register, out Term? value) && value.Width >= width ? terms.Truncate(value, width) : terms.Undefined(width);
	}
}
