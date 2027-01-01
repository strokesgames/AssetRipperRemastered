namespace AssetRipper.Export.Tests.ProjectRepair.Unity;

/// <summary>
/// Logs of real runs of Unity, without the lines that do not matter. Only names and paths are changed.
/// </summary>
internal static class UnityLogs
{
	/// <summary>
	/// The folder that Unity opened in all of these logs.
	/// </summary>
	public const string Project = "/work/Unity";

	/// <summary>
	/// 2022.3.62f3: all scripts are compiled.
	/// </summary>
	public const string Accepted = """
		[Licensing::Module] Trying to connect to existing licensing client channel...
		Built from '2022.3/respin/2022.3.62f2-4af31df585-v2' branch; Version is '2022.3.62f3 (96770f904ca7) revision 9860879'; Using compiler version '192829333'; Build Type 'Release'
		- Loaded All Assemblies, in  0.431 seconds
		Application.AssetDatabase Initial Refresh Start
		[176/505    1s] MovedFromExtractor Library/Bee/artifacts/mvdfrm/Shop.dll_C2ECBB3A0DF77958.mvfrm
		[503/505   40s] CopyFiles Library/ScriptAssemblies/Assembly-CSharp.pdb
		[504/505    0s] CopyFiles Library/ScriptAssemblies/Assembly-CSharp.dll
		*** Tundra build success (42.15 seconds), 4 items updated, 505 evaluated
		Assets\Scripts\Assembly-CSharp\Game\Shop.cs(35,18): warning CS0414: The field 'Shop.layer' is assigned but its value is never used
		AssetDatabase: script compilation time: 174.229906s
		Begin MonoManager ReloadAssembly
		- Loaded All Assemblies, in 12.067 seconds
		Refreshing native plugins compatible for Editor in 0.00 ms, found 0 plugins.
		""";

	/// <summary>
	/// 7000.0.0a23: the scripts are compiled without Tundra.
	/// </summary>
	public const string AcceptedByUnity7 = """
		Application.AssetDatabase Initial Refresh Start
		[Package Manager] Done resolving packages in 10.19 seconds
		[ScriptCompilation] Requested script compilation because: Assembly Definition File(s) changed
		Beginning build. Restoring: False
		DisplayProgressbar: Compiling Scripts
		Done Building configuration 'Release' (117.6516636s)
		Csc Assembly-CSharp.dll
		MSBuild project cache: 0 hit, 4 missed, at /cache/msbuild
		AssetDatabase: script compilation time: 120.050384s
		Begin MonoManager ReloadAssembly
		""";

	/// <summary>
	/// 2022.3.62f3: one of Unity's own tools cannot read a library.
	/// </summary>
	public const string RefusedLibrary = """
		Application.AssetDatabase Initial Refresh Start
		[315/505    1s] WriteText Library/Bee/artifacts/1900b0aE.dag/Game.dll.mvfrm.rsp
		[316/505    0s] MovedFromExtractor Library/Bee/artifacts/mvdfrm/Unity.XR.Interaction.Toolkit.dll_C2ECBB3A0DF77958.mvfrm
		##### CommandLine
		"netcorerun.exe" "ApiUpdater.MovedFromExtractor.exe" "Library\Bee\artifacts\mvdfrm\Unity.XR.Interaction.Toolkit.dll_C2ECBB3A0DF77958.mvfrm" "Assets\Plugins\Unity.XR.Interaction.Toolkit.dll"
		##### ExitCode
		-1
		##### Output
		System.NullReferenceException: Object reference not set to an instance of an object.

		   at ApiUpdater.MovedFromOptimizer.Program.Main(String[] args)
		*** Tundra build failed (14.32 seconds), 316 items updated, 505 evaluated
		## Script Compilation Error for: MovedFromExtractor Library/Bee/artifacts/mvdfrm/Unity.XR.Interaction.Toolkit.dll_C2ECBB3A0DF77958.mvfrm
		## CmdLine: "netcorerun.exe" "ApiUpdater.MovedFromExtractor.exe" "Library\Bee\artifacts\mvdfrm\Unity.XR.Interaction.Toolkit.dll_C2ECBB3A0DF77958.mvfrm" "Assets\Plugins\Unity.XR.Interaction.Toolkit.dll"
		## Output:
		System.NullReferenceException: Object reference not set to an instance of an object.
		   at ApiUpdater.MovedFromOptimizer.Program.CollectMovedFromTypeNamesFromAssembly(String assemblyPath, StreamWriter outputFile, IAPIUpdaterListener logger)
		   at ApiUpdater.MovedFromOptimizer.Program.Main(String[] args)

		System.NullReferenceException: Object reference not set to an instance of an object.
		   at ApiUpdater.MovedFromOptimizer.Program.Main(String[] args)
		AssetDatabase: script compilation time: 57.522451s
		Scripts have compiler errors.
		Exiting without the bug reporter. Application will terminate with return code 1
		""";

	/// <summary>
	/// 2022.3.62f3: two errors in the scripts. Unity writes them three times.
	/// </summary>
	public const string Errors = """
		Assets\Scripts\Assembly-CSharp\Game\Reader (1).cs(12,21): error CS0227: Unsafe code may only appear if compiling with /unsafe
		Assets\Scripts\Shop\Shop.cs(462,32): error CS0103: The name 'Prices' does not exist in the current context
		*** Tundra build failed (63.60 seconds - 0:01:03), 187 items updated, 505 evaluated
		## Script Compilation Error for: Csc Library/Bee/artifacts/1900b0aE.dag/Assembly-CSharp.dll (+2 others)
		## CmdLine: "dotnet.exe" exec "csc.dll" /nostdlib /noconfig /shared "@Library/Bee/artifacts/1900b0aE.dag/Assembly-CSharp.rsp" "@Library/Bee/artifacts/1900b0aE.dag/Assembly-CSharp.rsp2"
		## Output:
		Assets\Scripts\Assembly-CSharp\Game\Reader (1).cs(12,21): error CS0227: Unsafe code may only appear if compiling with /unsafe
		Assets\Scripts\Shop\Shop.cs(462,32): error CS0103: The name 'Prices' does not exist in the current context

		Assets\Scripts\Shop\Door.cs(12,18): warning CS0414: The field 'Door.elapsed' is assigned but its value is never used
		Assets\Scripts\Assembly-CSharp\Game\Reader (1).cs(12,21): error CS0227: Unsafe code may only appear if compiling with /unsafe. Enable "Allow 'unsafe' code" in Player Settings to fix this error.
		Assets\Scripts\Shop\Shop.cs(462,32): error CS0103: The name 'Prices' does not exist in the current context
		AssetDatabase: script compilation time: 88.554158s
		Scripts have compiler errors.
		Exiting without the bug reporter. Application will terminate with return code 1
		""";
}
