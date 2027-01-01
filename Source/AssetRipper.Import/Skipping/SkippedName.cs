using AsmResolver.DotNet;
using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.AssetCreation;

namespace AssetRipper.Import.Skipping;

/// <summary>
/// Names assets in the messages of a <see cref="SkipReport"/>.
/// </summary>
/// <remarks>
/// The assets are damaged or half processed, so nothing here may throw.
/// </remarks>
public static class SkippedName
{
	/// <summary>
	/// Names an asset, a scene, a game file, or a part of a script assembly.
	/// </summary>
	public static string Of(object thing)
	{
		try
		{
			return Describe(thing);
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			return $"A damaged {thing.GetType().Name}";
		}
	}

	private static string Describe(object thing)
	{
		return thing switch
		{
			IUnityObjectBase asset => Of(asset),
			SceneDefinition scene => $"Scene '{scene.Path}'",
			AssetCollection collection => $"File '{collection.Name}'",
			AssemblyDefinition assembly => $"Assembly '{assembly.Name}'",
			ModuleDefinition module => $"Assembly '{module.Assembly?.Name}'",
			TypeDefinition type => $"Script '{type.FullName}'",
			MethodDefinition method => $"Method '{method.Name}' of script '{method.DeclaringType?.FullName}'",
			_ => thing.ToString() ?? "",
		};
	}

	/// <summary>
	/// Names the game file that something comes from, or gets null if it is not from one file.
	/// </summary>
	public static string? OfFile(object thing)
	{
		try
		{
			return thing switch
			{
				IUnityObjectBase asset => OfFile(asset),
				TypeDefinition type => type.DeclaringModule?.Name,
				MethodDefinition method => method.DeclaringModule?.Name,
				_ => null,
			};
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			return null;
		}
	}

	/// <summary>
	/// Names an asset by its type, name and path ID, such as "AnimationClip 'Run' (path ID 12)".
	/// </summary>
	public static string Of(IUnityObjectBase asset)
	{
		string name = GetName(asset);
		return name.Length == 0
			? $"{asset.ClassName} (path ID {asset.PathID})"
			: $"{asset.ClassName} '{name}' (path ID {asset.PathID})";
	}

	/// <summary>
	/// Names the game file of an asset. A file inside of an asset bundle is followed by the name of the bundle.
	/// </summary>
	public static string OfFile(IUnityObjectBase asset) => OfFile(asset.Collection);

	/// <inheritdoc cref="OfFile(IUnityObjectBase)"/>
	public static string OfFile(AssetCollection collection)
	{
		return collection.Bundle is SerializedBundle bundle ? $"{collection.Name} ({bundle.Name})" : collection.Name;
	}

	/// <summary>
	/// Gets the name of an asset, or an empty string if it has none.
	/// </summary>
	internal static string GetName(IUnityObjectBase asset)
	{
		try
		{
			string name = asset.GetBestName();
			// An unreadable asset without a name has a made-up one, which nobody would recognize.
			return name == asset.ClassName || (asset is UnreadableObject && name.StartsWith($"Unreadable{asset.ClassName}_", StringComparison.Ordinal)) ? "" : name;
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			return "";
		}
	}
}
