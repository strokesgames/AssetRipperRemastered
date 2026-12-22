using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;

/// <summary>
/// The registers at a call. A register that the test does not set is undefined.
/// </summary>
internal sealed class RegisterArguments : ICallArguments
{
	private readonly TermFactory terms;
	private readonly Dictionary<Register, Term> registers = [];

	public RegisterArguments(TermFactory terms)
	{
		this.terms = terms;
	}

	/// <summary>
	/// Sets a register. The bits above a narrow value are undefined.
	/// </summary>
	public RegisterArguments Set(Register register, Term value)
	{
		registers[register] = value;
		return this;
	}

	public ImmutableArray<Term>? Read(MethodPlacement placement)
	{
		return [.. placement.Arguments.Select(a => Read(a.Pieces[0].Location.Register, a.Type.Width))];
	}

	public Term ReadMethodInfo(MethodPlacement placement)
	{
		return Read(placement.MethodInfo.Register, 64);
	}

	private Term Read(Register register, int width)
	{
		return registers.TryGetValue(register, out Term? value) && value.Width >= width ? terms.Truncate(value, width) : terms.Undefined(width);
	}
}
