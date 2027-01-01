using AssetRipper.Assets;
using System.Reflection;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// An asset that works until somebody reads or sets one of its properties. Put it into a game with <see cref="Replace"/>.
/// </summary>
/// <remarks>
/// This stands for damage that nobody has seen yet, in places where no real damage is known to throw.
/// </remarks>
public class FailingAsset : DispatchProxy
{
	private IUnityObjectBase? asset;
	private string property = "";

	/// <summary>
	/// Puts a failing copy in the place of an asset, so every reference to the asset leads to the copy.
	/// </summary>
	/// <param name="asset">The asset that has everything else.</param>
	/// <param name="property">The name of the property that throws.</param>
	public static T Replace<T>(T asset, string property) where T : class, IUnityObjectBase
	{
		T result = Create<T, FailingAsset>();
		FailingAsset proxy = (FailingAsset)(object)result;
		proxy.asset = asset;
		proxy.property = property;
		asset.Collection.ReplaceAsset(result);
		return result;
	}

	protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
	{
		if (targetMethod!.Name == $"get_{property}" || targetMethod.Name == $"set_{property}")
		{
			throw new InvalidOperationException("Simulated failure.");
		}
		return targetMethod.Invoke(asset, args);
	}
}
