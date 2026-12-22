using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// What the parts of the evaluator share while they evaluate one path.
/// </summary>
internal sealed class IlContext
{
	/// <summary>
	/// The types of the game.
	/// </summary>
	public ManagedModel Model { get; }

	/// <summary>
	/// The meaning of instruction operands.
	/// </summary>
	public IIlMembers Members { get; }

	/// <summary>
	/// The factory of the method.
	/// </summary>
	public TermFactory Terms { get; }

	/// <summary>
	/// The effects and the memory of the path.
	/// </summary>
	public EffectRecorder Recorder { get; }

	/// <summary>
	/// Access to values of any type.
	/// </summary>
	public IlMemory Memory { get; }

	/// <summary>
	/// What else is known about the path.
	/// </summary>
	public IlTrace Trace { get; } = new();

	public IlContext(ManagedModel model, IIlMembers members, ITypeLayout layout, TermFactory terms, EffectRecorder recorder)
	{
		Model = model;
		Members = members;
		Terms = terms;
		Recorder = recorder;
		Memory = new IlMemory(terms, layout, recorder);
	}

	/// <inheritdoc cref="IlConversions.FromLocation(TermFactory, Term, ManagedType)"/>
	public IlValue FromLocation(Term term, ManagedType type)
	{
		return IlConversions.FromLocation(Terms, term, type);
	}

	/// <inheritdoc cref="IlConversions.ToLocation(ManagedModel, TermFactory, IlValue, ManagedType)"/>
	public Term ToLocation(IlValue value, ManagedType type)
	{
		return IlConversions.ToLocation(Model, Terms, value, type);
	}
}
