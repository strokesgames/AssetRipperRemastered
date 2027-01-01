using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Gives an exception a copy of the code behind its handler.
/// </summary>
/// <remarks>
/// <para>
/// Unity 2020 and older write a <c>finally</c> block once for all ways through it. The handler only puts the exception into a variable and
/// goes on in the block. Two more variables hold a list of numbers that say where the method goes on behind the block, and how many there
/// are. An exception comes with an empty list. So where the ways meet, nothing is left of what the code relies on: which place of the list
/// is read, for example.
/// </para>
/// <para>
/// A copy of the code keeps both ways apart, as if the compiler had written it twice. That changes nothing about what the method does, and
/// the way in the copy ends where the exception is thrown again.
/// </para>
/// </remarks>
internal static class HandlerExits
{
	/// <summary>
	/// The method with a copy of its code behind each handler that only passes its exception to other code, or null if there is none.
	/// </summary>
	public static MethodCode? TrySeparate(MethodCode code)
	{
		if (code.Handlers is not { } handlers)
		{
			return null;
		}
		int[] passing = [.. handlers.GetUsed().Where(h => h is { Index: < HandlerDistances.MaximumExitCount, Frame: { Continuations.Length: 1, ExitDistance: 0 } } && OnlyPassesOn(code, h)).Select(h => h.Index)];
		return passing.Length == 0
			? null
			: new MethodCode(code.Address, code.Ranges, code.Bytes, code.IsExact, code.Processor) { Handlers = handlers.SeparateExits(passing, code) };
	}

	/// <summary>
	/// Whether the code of a handler neither tests nor calls anything.
	/// </summary>
	private static bool OnlyPassesOn(MethodCode code, NativeHandler handler)
	{
		ulong distance = HandlerDistances.Get(handler.Index);
		if (code.Handlers!.Parts.Where(p => p.Distance == distance).ToArray() is not [HandlerPart part])
		{
			return false;
		}
		InstructionReader reader = InstructionReader.Create(code.Processor, part.Bytes, part.Range.Start);
		ulong address = part.Range.Start;
		while (part.Range.Contains(address) && reader.Read(address) is { } instruction)
		{
			if (instruction.FlowControl is not FlowControl.Next)
			{
				return instruction.FlowControl is FlowControl.Return;
			}
			address = instruction.NextIP;
		}
		return false;
	}
}
