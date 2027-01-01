using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Where the exceptions go that are thrown while a function runs.
/// </summary>
/// <remarks>
/// Only a call can throw. The addresses of moved code are the moved ones.
/// </remarks>
internal sealed class FunctionHandlers
{
	private readonly ImmutableArray<ProtectedRange> ranges;
	private readonly bool countsFromReturn;

	/// <summary>
	/// The handlers by number.
	/// </summary>
	public ImmutableArray<NativeHandler> Handlers { get; }

	/// <summary>
	/// The code that is not in the ranges of the function.
	/// </summary>
	public ImmutableArray<HandlerPart> Parts { get; }

	/// <summary>
	/// Whether every exception leaves the function.
	/// </summary>
	public bool IsEmpty => Handlers.IsEmpty && ranges.All(r => r.Handler == ProtectedRange.None);

	/// <summary>
	/// How the handlers find the frame of the function if they are functions of their own, otherwise null. That is the same for all of them.
	/// </summary>
	public SeparateHandler? SeparateFrame => Handlers.IsEmpty ? null : Handlers[0].Frame;

	/// <param name="handlers">The handlers.</param>
	/// <param name="parts">Their code if it is not in the function.</param>
	/// <param name="ranges">The ranges, which do not overlap. Nothing is known about what is between them.</param>
	/// <param name="countsFromReturn">
	/// Whether the address that a call returns to decides about it. Otherwise it is any address inside the call.
	/// </param>
	public FunctionHandlers(ImmutableArray<NativeHandler> handlers, ImmutableArray<HandlerPart> parts, IEnumerable<ProtectedRange> ranges, bool countsFromReturn)
	{
		Handlers = handlers;
		Parts = parts;
		this.ranges = [.. ranges.Where(r => r.Start < r.End).OrderBy(r => r.Start)];
		this.countsFromReturn = countsFromReturn;
	}

	/// <summary>
	/// Finds where an exception from a call goes.
	/// </summary>
	/// <param name="call">The call.</param>
	/// <param name="handler">The handler, or null if the exception leaves the function.</param>
	/// <returns>False if that is not known.</returns>
	public bool TryFind(NativeInstruction call, out NativeHandler? handler)
	{
		int number = Find(call.IP);
		// Compilers put an instruction behind a call at the end of a range, so that both addresses are on the same side.
		if (number == ProtectedRange.Unknown || number != Find(countsFromReturn ? call.NextIP : call.NextIP - 1))
		{
			handler = null;
			return false;
		}
		handler = number == ProtectedRange.None ? null : Handlers[number];
		return true;
	}

	/// <summary>
	/// The same table with other handlers in place of some.
	/// </summary>
	/// <param name="replacements">For each handler, the number of the one that takes its place, or one of the constants of <see cref="ProtectedRange"/>.</param>
	public FunctionHandlers Replace(int[] replacements)
	{
		return new FunctionHandlers(Handlers, Parts, ranges.Select(r => r.Handler >= 0 ? r with { Handler = replacements[r.Handler] } : r), countsFromReturn);
	}

	/// <summary>
	/// The same table for a function that goes on in a copy of its own code behind some handlers.
	/// </summary>
	/// <param name="handlers">The numbers of these handlers, each of which is a function of its own.</param>
	/// <param name="code">The code of the function.</param>
	public FunctionHandlers SeparateExits(IEnumerable<int> handlers, MethodCode code)
	{
		ImmutableArray<NativeHandler>.Builder changed = Handlers.ToBuilder();
		List<HandlerPart> parts = [.. Parts];
		List<ProtectedRange> all = [.. ranges];
		foreach (int index in handlers)
		{
			ulong distance = HandlerDistances.GetExit(index);
			SeparateHandler frame = Handlers[index].Frame!;
			changed[index] = Handlers[index] with { Frame = frame with { Continuations = [.. frame.Continuations.Select(c => c + distance)], ExitDistance = distance } };
			parts.AddRange(code.Ranges.Select((r, i) => new HandlerPart(r, distance, code.Bytes[i])));
			// The ranges of moved code are behind all others.
			all.AddRange(ranges.Where(r => r.Start < HandlerDistances.Get(0)).Select(r => new ProtectedRange(r.Start + distance, r.End + distance, r.Handler)));
		}
		return new FunctionHandlers(changed.ToImmutable(), [.. parts], all, countsFromReturn);
	}

	/// <summary>
	/// The handlers to which at least one call leads.
	/// </summary>
	public IEnumerable<NativeHandler> GetUsed()
	{
		return Handlers.Where(h => ranges.Any(r => r.Handler == h.Index));
	}

	/// <summary>
	/// The handler that starts at an address, or null.
	/// </summary>
	public NativeHandler? FindStart(ulong address)
	{
		return Handlers.FirstOrDefault(h => h.Address == address);
	}

	/// <summary>
	/// The handler to whose own code an address belongs, or null if it is in the function itself.
	/// </summary>
	public NativeHandler? FindSeparate(ulong address)
	{
		ulong distance = Parts.FirstOrDefault(p => address >= p.Range.Start + p.Distance && address < p.Range.End + p.Distance)?.Distance ?? 0;
		return distance == 0 ? null : Handlers.FirstOrDefault(h => HandlerDistances.Get(h.Index) == distance);
	}

	private int Find(ulong address)
	{
		int low = 0;
		int high = ranges.Length - 1;
		while (low <= high)
		{
			int middle = (low + high) / 2;
			if (address < ranges[middle].Start)
			{
				high = middle - 1;
			}
			else if (address >= ranges[middle].End)
			{
				low = middle + 1;
			}
			else
			{
				return ranges[middle].Handler;
			}
		}
		return ProtectedRange.Unknown;
	}
}
