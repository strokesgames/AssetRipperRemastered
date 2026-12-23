using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Something that a native function does on one path.
/// </summary>
internal abstract record NativeEvent;

/// <summary>
/// A call, or a jump that ends the function with a call.
/// </summary>
/// <param name="Target">The address that is called, or 0 if the code computes it.</param>
/// <param name="Name">The name of the function if the loader finds it by name, otherwise null.</param>
/// <param name="Arguments">The registers that pass integers and pointers, in the order of the platform.</param>
/// <param name="Result">The value in the register for results afterwards.</param>
/// <param name="ResultBuffer">
/// The address at which the function certainly puts a large result, if a register has it that passes nothing else. Otherwise null, and then
/// it can still be among the arguments.
/// </param>
/// <param name="Pointee">What is at the address in the first argument if that is in the function's own stack frame, otherwise null.</param>
internal sealed record NativeCall(ulong Target, string? Name, ImmutableArray<Term> Arguments, Term Result, Term? ResultBuffer = null, Term? Pointee = null) : NativeEvent;

/// <summary>
/// A write to memory outside the function's own stack frame.
/// </summary>
/// <remarks>
/// The frame of the caller counts as outside, except for the space that Windows code may use for its first four arguments.
/// </remarks>
/// <param name="Address">The address.</param>
/// <param name="Size">The number of bytes.</param>
/// <param name="Value">The value, which is undefined if the function computes it in a way that is not followed.</param>
internal sealed record NativeStore(Term Address, int Size, Term Value) : NativeEvent;

/// <summary>
/// A condition that holds on this path because of a jump.
/// </summary>
/// <param name="Condition">The condition, which is undefined if it is not followed.</param>
internal sealed record NativeCondition(Term Condition) : NativeEvent;

/// <summary>
/// An instruction that orders memory accesses.
/// </summary>
internal sealed record NativeBarrier : NativeEvent;
