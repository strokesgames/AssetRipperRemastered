using AssetRipper.Assets;
using AssetRipper.Assets.Metadata;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Subclasses.AnimationEvent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.JustMakeItCompile;

/// <summary>
/// Finds methods that serialized data calls by name: UnityEvent persistent calls and AnimationEvents.
/// </summary>
/// <remarks>
/// Shells must keep these methods, because scenes and prefabs refer to them by name.
/// </remarks>
public static class SerializedCallbackCollector
{
	/// <summary>
	/// The listener modes of UnityEngine.Events.PersistentListenerMode.
	/// </summary>
	public enum ListenerMode
	{
		EventDefined = 0,
		Void = 1,
		Object = 2,
		Int = 3,
		Float = 4,
		String = 5,
		Bool = 6,
	}

	public sealed record class UnityEventCall(IMonoScript TargetScript, string MethodName, ListenerMode Mode, string? ObjectArgumentType);

	public sealed class Result
	{
		public List<UnityEventCall> UnityEventCalls { get; } = [];
		public SortedSet<string> AnimationEventFunctions { get; } = new(StringComparer.Ordinal);
		public int MonoBehavioursScanned { get; set; }
		public int MonoBehavioursWithoutStructure { get; set; }
	}

	public static Result Collect(GameData gameData)
	{
		Result result = new();
		foreach (IUnityObjectBase asset in gameData.GameBundle.FetchAssets())
		{
			switch (asset)
			{
				case IMonoBehaviour behaviour:
					SerializableStructure? structure;
					try
					{
						structure = behaviour.LoadStructure();
					}
					catch (Exception)
					{
						structure = null;
					}
					if (structure is null)
					{
						result.MonoBehavioursWithoutStructure++;
						continue;
					}
					result.MonoBehavioursScanned++;
					Walk(structure, behaviour, result, 0);
					break;
				case IAnimationClip clip:
					foreach (IAnimationEvent animationEvent in clip.Events_C74)
					{
						string function = animationEvent.FunctionName.String;
						if (function.Length > 0)
						{
							result.AnimationEventFunctions.Add(function);
						}
					}
					break;
			}
		}
		return result;
	}

	private static void Walk(SerializableStructure structure, IMonoBehaviour owner, Result result, int depth)
	{
		if (depth > 32)
		{
			return;
		}
		if (structure.TryGetField("m_PersistentCalls", out SerializableValue persistentCalls)
			&& persistentCalls.CValue is SerializableStructure group
			&& group.TryGetField("m_Calls", out SerializableValue calls)
			&& calls.CValue is IUnityAssetBase[] callArray)
		{
			foreach (IUnityAssetBase element in callArray)
			{
				if (element is SerializableStructure call)
				{
					ReadCall(call, owner, result);
				}
			}
		}
		foreach (SerializableValue field in structure.Fields)
		{
			switch (field.CValue)
			{
				case SerializableStructure child:
					Walk(child, owner, result, depth + 1);
					break;
				case IUnityAssetBase[] array:
					foreach (IUnityAssetBase item in array)
					{
						if (item is SerializableStructure element)
						{
							Walk(element, owner, result, depth + 1);
						}
					}
					break;
			}
		}
	}

	private static void ReadCall(SerializableStructure call, IMonoBehaviour owner, Result result)
	{
		string method = call.TryGetField("m_MethodName", out SerializableValue methodValue) && methodValue.CValue is Utf8String name ? name.String : "";
		if (method.Length == 0 || !call.TryGetField("m_Target", out SerializableValue targetValue))
		{
			return;
		}
		IPPtr target = targetValue.AsPPtr;
		if (target.PathID == 0 || !owner.Collection.TryGetAsset(target.FileID, target.PathID, out IUnityObjectBase? targetAsset))
		{
			return;
		}
		if (targetAsset is not IMonoBehaviour targetBehaviour || targetBehaviour.ScriptP is not IMonoScript script)
		{
			// Calls on engine components (for example GameObject.SetActive) need no script.
			return;
		}
		ListenerMode mode = call.TryGetField("m_Mode", out SerializableValue modeValue) ? (ListenerMode)modeValue.AsInt32 : ListenerMode.EventDefined;
		string? objectType = null;
		if (call.TryGetField("m_Arguments", out SerializableValue arguments) && arguments.CValue is SerializableStructure argumentStructure
			&& argumentStructure.TryGetField("m_ObjectArgumentAssemblyTypeName", out SerializableValue typeName) && typeName.CValue is Utf8String typeString)
		{
			objectType = typeString.String;
		}
		result.UnityEventCalls.Add(new UnityEventCall(script, method, mode, objectType));
	}
}
