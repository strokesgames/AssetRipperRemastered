namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// The kinds of values that the check of an iterator tells apart.
/// </summary>
internal enum IteratorValueKind
{
	/// <summary>
	/// Anything else.
	/// </summary>
	Other,
	/// <summary>
	/// The object with the states.
	/// </summary>
	States,
	/// <summary>
	/// The state at the start of the method, minus a number.
	/// </summary>
	State,
	/// <summary>
	/// Whether the state is a certain number.
	/// </summary>
	IsState,
	/// <summary>
	/// Whether the state is not a certain number.
	/// </summary>
	IsNotState,
	/// <summary>
	/// The object that the iterator was called on, read at the start of the method.
	/// </summary>
	Object,
	/// <summary>
	/// A constant <see cref="int"/>.
	/// </summary>
	Number,
	/// <summary>
	/// The address of a local.
	/// </summary>
	Local,
	/// <summary>
	/// The address of a variable in the object with the states.
	/// </summary>
	Place,
}
