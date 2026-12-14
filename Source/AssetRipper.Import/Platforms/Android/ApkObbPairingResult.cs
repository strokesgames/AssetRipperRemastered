namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// The outcome of validating an APK together with its OBB files.
/// </summary>
public sealed class ApkObbPairingResult
{
	/// <summary>
	/// Creates a result.
	/// </summary>
	/// <param name="apk">The APK report.</param>
	/// <param name="obbs">The OBB reports, in the order the files were given.</param>
	public ApkObbPairingResult(AndroidPackageFileReport apk, IReadOnlyList<AndroidPackageFileReport> obbs)
	{
		Apk = apk;
		Obbs = obbs;
	}

	/// <summary>
	/// The APK report.
	/// </summary>
	public AndroidPackageFileReport Apk { get; }

	/// <summary>
	/// The OBB reports, in the order the files were given.
	/// </summary>
	public IReadOnlyList<AndroidPackageFileReport> Obbs { get; }

	/// <summary>
	/// The APK report followed by the OBB reports.
	/// </summary>
	public IEnumerable<AndroidPackageFileReport> Files => Obbs.Prepend(Apk);

	/// <summary>
	/// The file that has the main OBB role, if any.
	/// </summary>
	public AndroidPackageFileReport? MainObb => Obbs.FirstOrDefault(obb => obb.Role == ObbRole.Main);

	/// <summary>
	/// The file that has the patch OBB role, if any.
	/// </summary>
	public AndroidPackageFileReport? PatchObb => Obbs.FirstOrDefault(obb => obb.Role == ObbRole.Patch);

	/// <summary>
	/// Whether no file has an error, so the files can be loaded together.
	/// </summary>
	public bool CanLoad => !Files.Any(file => file.HasErrors);

	/// <summary>
	/// The paths to load: the APK, then the main OBB, then the patch OBB.
	/// </summary>
	/// <remarks>
	/// The loader lets later OBB files override earlier ones, so this order makes the patch override the main file.
	/// </remarks>
	/// <returns>The paths, or an empty list when <see cref="CanLoad"/> is <see langword="false"/>.</returns>
	public IReadOnlyList<string> GetLoadOrder()
	{
		if (!CanLoad)
		{
			return [];
		}

		List<string> paths = [Apk.Path];
		if (MainObb is { } main)
		{
			paths.Add(main.Path);
		}
		if (PatchObb is { } patch)
		{
			paths.Add(patch.Path);
		}
		return paths;
	}
}
