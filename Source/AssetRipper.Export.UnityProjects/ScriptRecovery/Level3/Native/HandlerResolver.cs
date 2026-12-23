using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Looks at the first instructions of the handlers in a function, because the tables alone do not tell two things.
/// </summary>
/// <remarks>
/// <para>
/// A compiler makes a landing pad for each call and brings those together that do the same: then one is nothing but a jump to another.
/// </para>
/// <para>
/// The C++ code of a <c>catch</c> has to end the handler if it throws itself. So a call in it has a landing pad that does this and passes
/// the exception on. It is the same as if there were none.
/// </para>
/// </remarks>
internal sealed class HandlerResolver
{
	private const int MaximumInstructions = 32;

	private readonly LifterServices services;

	public HandlerResolver(LifterServices services)
	{
		this.services = services;
	}

	/// <summary>
	/// The code with handlers that all do something.
	/// </summary>
	public MethodCode Resolve(MethodCode code)
	{
		if (code.Handlers is not { } handlers || handlers.Handlers.All(h => h.Frame is not null))
		{
			// On Windows, a handler is a function of its own.
			return code;
		}
		InstructionReader[] readers = [.. code.Bytes.Select((b, i) => InstructionReader.Create(code.Processor, b, code.Ranges[i].Start))];
		int[] replacements = [.. handlers.Handlers.Select(h => h.Selector == NativeHandler.Cleanup ? FindNext(h) : FindTarget(h))];
		for (int i = 0; i < replacements.Length; i++)
		{
			for (int j = 0; j < replacements.Length && replacements[i] >= 0 && replacements[replacements[i]] != replacements[i]; j++)
			{
				replacements[i] = replacements[replacements[i]];
			}
			if (replacements[i] >= 0 && replacements[replacements[i]] != replacements[i])
			{
				replacements[i] = ProtectedRange.Unknown;
			}
		}
		return new MethodCode(code.Address, code.Ranges, code.Bytes, code.IsExact, code.Processor) { Handlers = handlers.Replace(replacements) };

		NativeInstruction? Read(ulong address)
		{
			for (int i = 0; i < code.Ranges.Length; i++)
			{
				if (code.Ranges[i].Contains(address))
				{
					return readers[i].Read(address);
				}
			}
			return null;
		}

		// The handler to which another one only jumps, or the handler itself.
		int FindTarget(NativeHandler handler)
		{
			return Read(handler.Address) is { FlowControl: FlowControl.UnconditionalBranch, HasTarget: true } jump
				&& handlers.FindStart(jump.NearBranchTarget) is { } target && target.Selector == handler.Selector
					? target.Index
					: handler.Index;
		}

		// Where the exception goes from a handler that only passes it on.
		int FindNext(NativeHandler handler)
		{
			ulong address = handler.Address;
			HashSet<NativeRegister> headers = [services.Convention.Registers.Result];
			for (int i = 0; i < MaximumInstructions && Read(address) is { } instruction; i++)
			{
				address = instruction.NextIP;
				switch (instruction.FlowControl)
				{
					case FlowControl.UnconditionalBranch when instruction.HasTarget:
						address = instruction.NearBranchTarget;
						break;
					case FlowControl.Next when !instruction.HasEffect:
						bool isCopy = instruction.TryGetCopy(out NativeRegister target, out NativeRegister source) && headers.Contains(source);
						headers.RemoveWhere(instruction.Writes);
						if (isCopy)
						{
							headers.Add(target);
						}
						break;
					case FlowControl.Call when instruction.HasTarget && services.Helpers.Find(instruction.NearBranchTarget) is { Role: HelperRole.EndCatch }:
						headers.RemoveWhere(r => !services.Convention.IsPreserved(r));
						break;
					case FlowControl.Call when instruction.HasTarget && headers.Contains(services.GetHelperRegister(0)) && !services.IsFunction(instruction.NearBranchTarget):
						// By convention, such code ends by giving the exception back to the runtime of C++.
						return !handlers.TryFind(instruction, out NativeHandler? next) ? ProtectedRange.Unknown : next?.Index ?? ProtectedRange.None;
					default:
						return ProtectedRange.Unknown;
				}
			}
			return ProtectedRange.Unknown;
		}
	}
}
