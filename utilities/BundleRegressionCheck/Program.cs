using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using NUnit.Framework.Api;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;

internal static class Program
{
    public static int Main(string[] Args)
    {
        if (Args.Length != 3 && (Args.Length != 4 || Args[3] != "--measure"))
            throw new ArgumentException("Expected test assembly, selection file, expected test count and optional --measure");
        var expectedRuntime = int.Parse(Environment.GetEnvironmentVariable("HEDRA_EXPECT_RUNTIME_MAJOR") ?? "6");
        if (Environment.Version.Major != expectedRuntime) throw new InvalidOperationException($"Expected .NET {expectedRuntime}, got {Environment.Version}");
        var directory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        var assemblies = Directory.EnumerateFiles(directory, "*.dll").ToDictionary(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase);
        // Test-only dependencies are deliberately absent from the app's deps file.
        AssemblyLoadContext.Default.Resolving += (context, name) =>
            assemblies.TryGetValue(name.Name, out var path) ? context.LoadFromAssemblyPath(path) : null;
        return Run(Args[0], Args[1], int.Parse(Args[2]), Args.Length == 4);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string AssemblyPath, string SelectionPath, int Expected, bool IncludeMeasurements)
    {
        var runner = new NUnitTestAssemblyRunner(new DefaultTestAssemblyBuilder());
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(AssemblyPath));
        runner.Load(assembly, new Dictionary<string, object> {
            ["NumberOfTestWorkers"] = 0,
            ["WorkDirectory"] = Path.GetDirectoryName(Path.GetFullPath(AssemblyPath))
        });
        var filter = new Selection(File.ReadAllText(SelectionPath).Trim(), IncludeMeasurements);
        var count = runner.CountTestCases(filter);
        if (count != Expected)
        {
            Console.Error.WriteLine(runner.LoadedTest.ToXml(true).OuterXml);
            throw new InvalidOperationException($"Selection contains {count} cases, expected {Expected}; discovered={runner.LoadedTest.TestCaseCount}");
        }
        Console.WriteLine($"BUNDLE_REGRESSION_START runtime={Environment.Version} selected={count} assembly={AssemblyPath}");
        var listener = new Listener(IncludeMeasurements);
        var result = runner.Run(listener, filter);
        // Printing in the listener is swallowed by NUnit's active output capture.
        foreach (var message in listener.Messages) Console.Write(message);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(AssemblyPath)), "bundle-regression-result.xml"), result.ToXml(true).OuterXml);
        void Failures(ITestResult Item)
        {
            if (Item.HasChildren) foreach (var child in Item.Children) Failures(child);
            else if (Item.ResultState.Status == TestStatus.Failed)
                Console.Error.WriteLine($"BUNDLE_REGRESSION_FAILURE {Item.FullName}\n{Item.Message}\n{Item.StackTrace}");
        }
        Failures(result);
        Console.WriteLine($"BUNDLE_REGRESSION_RESULT runtime={Environment.Version} passed={result.PassCount} failed={result.FailCount} skipped={result.SkipCount} inconclusive={result.InconclusiveCount}");
        return result.PassCount == Expected && result.FailCount == 0 && result.SkipCount == 0 && result.InconclusiveCount == 0 ? 0 : 1;
    }

    private sealed class Selection : TestFilter
    {
        private readonly string[] _names;
        private readonly bool _includeMeasurements;
        internal Selection(string Text, bool IncludeMeasurements)
        {
            _includeMeasurements = IncludeMeasurements;
            var end = IncludeMeasurements ? ")" : ")&FullyQualifiedName!~Measure";
            const string prefix = "FullyQualifiedName~";
            if (!Text.StartsWith("(", StringComparison.Ordinal) || !Text.EndsWith(end, StringComparison.Ordinal))
                throw new ArgumentException("Unsupported regression selection");
            _names = Text.Substring(1, Text.Length - 1 - end.Length).Split('|').Select(part =>
                part.StartsWith(prefix, StringComparison.Ordinal) ? part.Substring(prefix.Length) :
                    throw new ArgumentException("Unsupported regression term")).ToArray();
            if (_names.Length == 0 || _names.Any(name => name.Length == 0 || name.Any(c => !char.IsLetterOrDigit(c) && c != '_' && c != '.')))
                throw new ArgumentException("Invalid regression term");
        }
        public override bool Pass(ITest Test) => Test.IsSuite ? Test.Tests.Any(Pass) : Match(Test);
        public override bool Match(ITest Test) => (_includeMeasurements || !Test.FullName.Contains("Measure", StringComparison.Ordinal)) &&
            _names.Any(name => Test.FullName.Contains(name, StringComparison.Ordinal));
        public override bool IsExplicitMatch(ITest Test) => Pass(Test);
        public override TNode AddToXml(TNode Parent, bool Recursive) => Parent.AddElement("bundle-selection");
    }

    private sealed class Listener : ITestListener
    {
        private readonly bool _captureMessages;
        internal readonly List<string> Messages = new List<string>();
        internal Listener(bool CaptureMessages) => _captureMessages = CaptureMessages;
        public void TestStarted(ITest Test) { }
        public void TestFinished(ITestResult Result)
        {
            if (Result.ResultState.Status == TestStatus.Failed)
                Console.Error.WriteLine($"BUNDLE_REGRESSION_FAILURE {Result.FullName}\n{Result.Message}\n{Result.StackTrace}");
        }
        public void TestOutput(TestOutput Output)
        {
            if (_captureMessages) Messages.Add(Output.Text);
            else Console.Write(Output.Text);
        }
        public void SendMessage(TestMessage Message) { if (_captureMessages) Messages.Add(Message.Message); }
    }
}
