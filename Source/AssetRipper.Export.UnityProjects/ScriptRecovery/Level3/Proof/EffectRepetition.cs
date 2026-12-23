using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Does the effects of a block again in another place.
/// </summary>
internal static class EffectRepetition
{
	/// <summary>
	/// Records an effect again.
	/// </summary>
	/// <param name="recorder">What has happened so far in the other place.</param>
	/// <param name="effect">The effect.</param>
	/// <param name="arguments">Its operands in the other place.</param>
	/// <returns>The value that the effect yields there, or null if it yields none.</returns>
	public static Term? Repeat(EffectRecorder recorder, Effect effect, ImmutableArray<Term> arguments)
	{
		switch (effect.Kind)
		{
			case EffectKind.Store:
				recorder.Store(effect.Origin, arguments[0], effect.Type!, arguments[1]);
				return null;
			case EffectKind.Call:
				return recorder.Call(effect.Origin, effect.Method!, arguments, effect.Evidence, effect.Frames, effect.NeverThrows);
			case EffectKind.VirtualCall:
				return recorder.VirtualCall(effect.Origin, effect.Method!, arguments, effect.Evidence);
			case EffectKind.Allocate:
				return recorder.Allocate(effect.Origin, effect.Type!);
			case EffectKind.AllocateArray:
				return recorder.AllocateArray(effect.Origin, effect.Result!.Type!, arguments[0]);
			case EffectKind.Box:
				return recorder.Box(effect.Origin, effect.Type!, arguments[0], effect.Result!.Type!);
			case EffectKind.LambdaCache:
				return recorder.CacheLambda(effect.Origin, effect.Type!, arguments[0], arguments[1], arguments[2]);
			case EffectKind.ClassInitialization:
				recorder.InitializeClass(effect.Origin, effect.Type!);
				return null;
			case EffectKind.NullCheck:
				recorder.CheckNotNull(effect.Origin, arguments[0]);
				return null;
			case EffectKind.ThrowIf:
				recorder.ThrowIf(effect.Origin, arguments[0], effect.Exception);
				return null;
			case EffectKind.MemoryBarrier:
				recorder.MemoryBarrier(effect.Origin);
				return null;
			default:
				throw new ArgumentOutOfRangeException(nameof(effect), effect.Kind, null);
		}
	}
}
