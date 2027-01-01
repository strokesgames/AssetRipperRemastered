namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// What is known about a method after an export was repaired until it compiles.
/// </summary>
internal enum RepairVerdict
{
	/// <summary>
	/// The compiler makes the same instructions of the source as the recovered body has.
	/// </summary>
	SameInstructions,

	/// <summary>
	/// The instructions differ, but both bodies certainly do the same.
	/// </summary>
	ProvenEqual,

	/// <summary>
	/// There is no proof, but both bodies did the same in every run, and all their code ran.
	/// </summary>
	EqualOnAllRuns,

	/// <summary>
	/// Both bodies do the same wherever they were compared, but some of their code was not compared: a loop with more rounds, or a part
	/// that never ran.
	/// </summary>
	EqualWhereCompared,

	/// <summary>
	/// The method does something else than before. Each of these is a defect of the repair or of the printed source.
	/// </summary>
	Different,

	/// <summary>
	/// Neither a proof nor a run says anything.
	/// </summary>
	NotDecided,

	/// <summary>
	/// There is no proof, and the method must not run because it works with files, the network, processes or raw memory.
	/// </summary>
	NotRun,

	/// <summary>
	/// The method is not in the compiled scripts, and nothing says why. Each of these is a defect.
	/// </summary>
	Lost,

	/// <summary>
	/// A compiler made the method for the source of another one, and the new compiler made something else for the same source.
	/// </summary>
	MadeByTheCompiler,

	/// <summary>
	/// A compiler made the method for the source of another one, for example a lambda expression, but that one was empty before the repair.
	/// So the source cannot show it.
	/// </summary>
	OnlyUsedByStubs,

	/// <summary>
	/// The repair has emptied the method and says so.
	/// </summary>
	ReplacedByRepair,

	/// <summary>
	/// The repair has removed the method and says so.
	/// </summary>
	RemovedByRepair,

	/// <summary>
	/// The method was empty before the repair, because its machine code could not be translated.
	/// </summary>
	StubBefore,
}
