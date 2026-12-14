namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// The identity of an Android application, as declared on the root element of its compiled <c>AndroidManifest.xml</c>.
/// </summary>
/// <param name="PackageName">The <c>package</c> attribute, or <see langword="null"/> when it is missing.</param>
/// <param name="VersionCode">The <c>android:versionCode</c> attribute, or <see langword="null"/> when it is missing or not an integer.</param>
/// <param name="VersionName">The <c>android:versionName</c> attribute, or <see langword="null"/> when it is missing.</param>
public sealed record AndroidManifestInfo(string? PackageName, int? VersionCode, string? VersionName)
{
	/// <summary>
	/// The resource id of <c>android:versionCode</c>.
	/// </summary>
	public const uint VersionCodeResourceId = 0x0101021B;
	/// <summary>
	/// The resource id of <c>android:versionName</c>.
	/// </summary>
	public const uint VersionNameResourceId = 0x0101021C;
	/// <summary>
	/// The namespace URI of Android attributes.
	/// </summary>
	public const string AndroidNamespace = "http://schemas.android.com/apk/res/android";

	private const string ManifestElementName = "manifest";
	private const string PackageAttributeName = "package";
	private const string VersionCodeAttributeName = "versionCode";
	private const string VersionNameAttributeName = "versionName";

	/// <summary>
	/// Reads the package name and version from a compiled manifest.
	/// </summary>
	/// <remarks>
	/// Attributes are matched by resource id first, because shrinking tools may blank the attribute name strings,
	/// and by name and namespace otherwise.
	/// </remarks>
	/// <param name="data">The bytes of <c>AndroidManifest.xml</c> as stored in the APK.</param>
	/// <param name="info">The manifest identity, when reading succeeds.</param>
	/// <param name="error">Why reading failed, when it fails.</param>
	/// <returns><see langword="true"/> if the data is a compiled manifest.</returns>
	public static bool TryRead(ReadOnlySpan<byte> data, [NotNullWhen(true)] out AndroidManifestInfo? info, [NotNullWhen(false)] out string? error)
	{
		info = null;
		if (!AndroidBinaryXmlReader.TryReadRootElement(data, out AndroidXmlElement? root, out error))
		{
			return false;
		}
		if (root.Name != ManifestElementName)
		{
			error = $"The root element is '{root.Name}', not '{ManifestElementName}'.";
			return false;
		}

		string? packageName = null;
		int? versionCode = null;
		string? versionName = null;
		foreach (AndroidXmlAttribute attribute in root.Attributes)
		{
			if (string.IsNullOrEmpty(attribute.Namespace) && attribute.Name == PackageAttributeName)
			{
				packageName = attribute.GetStringValue();
			}
			else if (IsAndroidAttribute(attribute, VersionCodeResourceId, VersionCodeAttributeName))
			{
				versionCode = attribute.GetIntegerValue();
			}
			else if (IsAndroidAttribute(attribute, VersionNameResourceId, VersionNameAttributeName))
			{
				versionName = attribute.GetStringValue();
			}
		}

		info = new AndroidManifestInfo(packageName, versionCode, versionName);
		return true;
	}

	private static bool IsAndroidAttribute(AndroidXmlAttribute attribute, uint resourceId, string name)
	{
		return attribute.ResourceId == resourceId
			|| (attribute.ResourceId == 0 && attribute.Name == name && attribute.Namespace == AndroidNamespace);
	}
}
