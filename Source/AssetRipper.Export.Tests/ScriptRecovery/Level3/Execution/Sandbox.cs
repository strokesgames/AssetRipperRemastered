using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using System.Collections.Frozen;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Makes sure that the code of a real game reaches nothing outside of the test when it runs: no files, no network, no other program.
/// </summary>
/// <remarks>
/// Every instruction that calls such a method of the class library becomes one that throws, and functions of native libraries become
/// functions of the engine, which only the test answers. A method that never comes to the instruction runs as usual.
/// </remarks>
internal static class Sandbox
{
	private const string Files = "files";
	private const string Network = "the network";
	private const string Programs = "other programs";
	private const string OtherCode = "code that is not known before";
	private const string Memory = "raw memory";
	private const string Threads = "threads";
	private const string Machine = "the settings of the machine";
	private const string Console = "the console";

	private static readonly (string Prefix, string Reason)[] Namespaces =
	[
		("System.Net", Network), ("System.Web", Network), ("System.ServiceModel", Network), ("System.Messaging", Network), ("System.Data.", Network),
		("System.IO.IsolatedStorage", Files), ("System.IO.Pipes", Files), ("System.IO.MemoryMappedFiles", Files), ("System.IO.Ports", Files),
		("Microsoft.Win32", Machine), ("System.Management", Machine), ("System.ServiceProcess", Programs), ("System.DirectoryServices", Network),
		("System.Reflection.Emit", OtherCode), ("System.CodeDom", OtherCode), ("Microsoft.CSharp", OtherCode), ("System.Runtime.Remoting", Network),
		("System.Security.AccessControl", Machine), ("System.Security.Principal", Machine),
	];

	private static readonly FrozenDictionary<string, string> Types = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		["System.IO.File"] = Files,
		["System.IO.FileInfo"] = Files,
		["System.IO.FileStream"] = Files,
		["System.IO.FileSystemInfo"] = Files,
		["System.IO.FileSystemWatcher"] = Files,
		["System.IO.Directory"] = Files,
		["System.IO.DirectoryInfo"] = Files,
		["System.IO.DriveInfo"] = Files,
		["System.IO.Compression.ZipFile"] = Files,
		["System.IO.Compression.ZipFileExtensions"] = Files,
		["System.Diagnostics.Process"] = Programs,
		["System.Diagnostics.Debugger"] = Programs,
		["System.Diagnostics.Debug"] = Programs,
		["System.Diagnostics.Trace"] = Programs,
		["System.Diagnostics.EventLog"] = Machine,
		["System.Diagnostics.PerformanceCounter"] = Machine,
		["System.Console"] = Console,
		["System.Runtime.InteropServices.Marshal"] = Memory,
		["System.Threading.Thread"] = Threads,
		["System.Threading.ThreadPool"] = Threads,
		["System.Threading.Timer"] = Threads,
		["System.Timers.Timer"] = Threads,
		["System.Threading.WaitHandle"] = Threads,
		["System.Threading.ManualResetEventSlim"] = Threads,
		["System.Threading.SemaphoreSlim"] = Threads,
		["System.Threading.SpinWait"] = Threads,
		["System.Threading.Tasks.Parallel"] = Threads,
		["System.Threading.Tasks.TaskFactory"] = Threads,
		["System.ComponentModel.BackgroundWorker"] = Threads,
	}.ToFrozenDictionary(StringComparer.Ordinal);

	private static readonly FrozenDictionary<string, string> Methods = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		["System.IO.Path::GetTempFileName"] = Files,
		["System.Environment::Exit"] = Programs,
		["System.Environment::FailFast"] = Programs,
		["System.Environment::SetEnvironmentVariable"] = Machine,
		["System.Environment::set_CurrentDirectory"] = Files,
		["System.Environment::set_ExitCode"] = Programs,
		["System.AppDomain::Load"] = OtherCode,
		["System.AppDomain::ExecuteAssembly"] = OtherCode,
		["System.AppDomain::CreateInstance"] = OtherCode,
		["System.AppDomain::CreateInstanceAndUnwrap"] = OtherCode,
		["System.AppDomain::Unload"] = OtherCode,
		["System.Activator::CreateInstanceFrom"] = OtherCode,
		["System.Activator::GetObject"] = Network,
		["System.Reflection.Assembly::Load"] = OtherCode,
		["System.Reflection.Assembly::LoadFrom"] = OtherCode,
		["System.Reflection.Assembly::LoadFile"] = OtherCode,
		["System.Reflection.Assembly::LoadWithPartialName"] = OtherCode,
		["System.Reflection.Assembly::UnsafeLoadFrom"] = OtherCode,
		["System.Reflection.MethodBase::Invoke"] = OtherCode,
		["System.Reflection.ConstructorInfo::Invoke"] = OtherCode,
		["System.Threading.Monitor::Wait"] = Threads,
		["System.Threading.Tasks.Task::Run"] = Threads,
		["System.Threading.Tasks.Task::Delay"] = Threads,
		["System.Threading.Tasks.Task::Start"] = Threads,
		["System.Threading.Tasks.Task::Wait"] = Threads,
		["System.Threading.Tasks.Task::WaitAll"] = Threads,
		["System.Threading.Tasks.Task::WaitAny"] = Threads,
	}.ToFrozenDictionary(StringComparer.Ordinal);

	/// <summary>
	/// Types of the forbidden namespaces that only hold values.
	/// </summary>
	private static readonly FrozenSet<string> Harmless = FrozenSet.ToFrozenSet(["System.Net.IPAddress", "System.Net.IPEndPoint", "System.Net.EndPoint", "System.Net.DnsEndPoint", "System.Net.WebUtility",
		"System.Net.NetworkCredential", "System.Net.WebHeaderCollection", "System.Net.Cookie", "System.Web.HttpUtility", "System.Data.DataTable", "System.Data.DataRow"], StringComparer.Ordinal);

	/// <summary>
	/// Closes all ways out of a module.
	/// </summary>
	/// <returns>False if the module has none.</returns>
	public static bool Close(ModuleDefinition module)
	{
		bool isChanged = false;
		MemberReference constructor = new TypeReference(module.CorLibTypeFactory.CorLibScope, "System", nameof(NotSupportedException))
			.CreateMemberReference(".ctor", MethodSignature.CreateInstance(module.CorLibTypeFactory.Void, [module.CorLibTypeFactory.String]));
		foreach (MethodDefinition method in module.GetAllTypes().SelectMany(t => t.Methods))
		{
			if (method.IsPInvokeImpl)
			{
				method.ImplementationMap = null;
				method.Attributes &= ~MethodAttributes.PInvokeImpl;
				method.ImplAttributes = (method.ImplAttributes & ~MethodImplAttributes.PreserveSig) | MethodImplAttributes.InternalCall;
				isChanged = true;
			}
			if (method.CilMethodBody is not { } body)
			{
				continue;
			}
			CilInstructionCollection il = body.Instructions;
			if (!il.Any(i => FindReason(i.Operand) is not null))
			{
				continue;
			}
			// The code grows, and then a short jump may not be long enough.
			il.ExpandMacros();
			for (int i = 0; i < il.Count; i++)
			{
				if (FindReason(il[i].Operand) is { } reason)
				{
					// Jumps to the instruction stay right if it is changed in place. Nothing comes to the code behind it any more.
					il[i].OpCode = CilOpCodes.Ldstr;
					il[i].Operand = $"The code of a game must not use {reason}.";
					il.InsertRange(i + 1, [new CilInstruction(CilOpCodes.Newobj, constructor), new CilInstruction(CilOpCodes.Throw)]);
					i += 2;
				}
			}
			il.OptimizeMacros();
			isChanged = true;
		}
		return isChanged;
	}

	/// <summary>
	/// What the code must not use, or null if it can use the operand of an instruction.
	/// </summary>
	public static string? FindReason(object? operand)
	{
		if (operand is MethodSpecification specification)
		{
			operand = specification.Method;
		}
		if (operand is MethodDefinition { IsPInvokeImpl: true })
		{
			return "a native library";
		}
		if (operand is not MemberReference { IsMethod: true, DeclaringType: { } owner, Name.Value: { } name } method || owner.Scope?.GetAssembly()?.Name?.Value is not { } assembly || !IsClassLibrary(assembly))
		{
			return null;
		}
		string type = (owner is TypeSpecification { Signature: { } signature } ? signature.GetUnderlyingTypeDefOrRef() ?? owner : owner).FullName;
		if (Harmless.Contains(type))
		{
			return null;
		}
		if (Types.TryGetValue(type, out string? reason) || Methods.TryGetValue($"{type}::{name}", out reason))
		{
			return reason;
		}
		foreach ((string prefix, string reasonOfSpace) in Namespaces)
		{
			if (type.StartsWith(prefix, StringComparison.Ordinal))
			{
				return reasonOfSpace;
			}
		}
		// A reader or document that gets a text gets the name of a file, or an address.
		bool hasName = ((MethodSignature)method.Signature!).ParameterTypes.FirstOrDefault()?.ElementType is ElementType.String;
		return hasName && (name is "Load" or "Save" && type.StartsWith("System.Xml", StringComparison.Ordinal)
			|| name is "Create" && type is "System.Xml.XmlReader" or "System.Xml.XmlWriter"
			|| name is ".ctor" && type is "System.IO.StreamReader" or "System.IO.StreamWriter" or "System.Xml.XmlTextReader" or "System.Xml.XmlTextWriter" or "System.Xml.XPath.XPathDocument")
			? Files
			: null;
	}

	private static bool IsClassLibrary(string assembly)
	{
		return assembly is "mscorlib" or "netstandard" or "System" || assembly.StartsWith("System.", StringComparison.Ordinal) || assembly.StartsWith("Microsoft.", StringComparison.Ordinal);
	}
}
