using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DOL.GS
{
    public class DOLScriptCompiler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private Compilation compiler;
        private Microsoft.CodeAnalysis.Emit.EmitResult lastEmitResult;
        private static List<PortableExecutableReference> referencedAssemblies;

        static DOLScriptCompiler()
        {
            referencedAssemblies = AppDomain.CurrentDomain
                                .GetAssemblies()
                                .Where(a => !a.IsDynamic)
                                .Select(a => a.Location)
                                .Where(s => !string.IsNullOrEmpty(s))
                                .Select(s => MetadataReference.CreateFromFile(s))
                                .ToList();

            var additionalReferences = GameServer.Instance.Configuration.AdditionalScriptAssemblies;

            foreach (var additionalReference in additionalReferences)
            {
                var dllName = additionalReference.EndsWith(".dll") ? additionalReference : additionalReference + ".dll";
                var probingPaths = new[] { ".", "lib", Path.GetDirectoryName(typeof(System.Runtime.GCSettings).GetTypeInfo().Assembly.Location) };
                var foundReference = false;
                foreach (var probingPath in probingPaths)
                {
                    var potentialReferenceFilePath = Path.Combine(probingPath, dllName);
                    if (File.Exists(potentialReferenceFilePath))
                    {
                        referencedAssemblies.Add(MetadataReference.CreateFromFile(potentialReferenceFilePath));
                        foundReference = true;
                        break;
                    }
                }
                if (foundReference == false) log.Error($"Reference not found: {additionalReference}");
            }
        }

        public bool HasErrors => !lastEmitResult.Success;

        public void SetToVisualBasicNet()
        {
            throw new NotSupportedException("Please migrate your scripts to C#.");
        }

        public Assembly Compile(FileInfo outputFile, IEnumerable<FileInfo> sourceFiles)
        {
            var syntaxTrees = sourceFiles.Where(file => file.Name != "AssemblyInfo.cs")
                .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file.FullName)));

            Compile(outputFile, syntaxTrees);
            if (HasErrors) return null;
            return Assembly.LoadFrom(outputFile.FullName);
        }

        public Assembly CompileFromSource(string code)
        {
            var assemblyName = "code_" + Guid.NewGuid() + ".dll";
            var syntaxTrees = new List<SyntaxTree>() { CSharpSyntaxTree.ParseText(code) };

            compiler = CreateCompilation(assemblyName, syntaxTrees);
            using var stream = new MemoryStream();
            lastEmitResult = compiler.Emit(stream);
            if (HasErrors) return null;

            return Assembly.Load(stream.ToArray());
        }

        private Compilation CreateCompilation(string assemblyName, IEnumerable<SyntaxTree> syntaxTrees)
        {
            var compilerParameters = new CSharpCompilationOptions(
                    outputKind: OutputKind.DynamicallyLinkedLibrary,
                    warningLevel: 2);
            return CSharpCompilation.Create(
                assemblyName,
                options: compilerParameters,
                references: referencedAssemblies,
                syntaxTrees: syntaxTrees);
        }

        private void Compile(FileInfo outputFile, IEnumerable<SyntaxTree> syntaxTrees)
        {
            compiler = CreateCompilation(outputFile.Name, syntaxTrees);
            lastEmitResult = compiler.Emit(outputFile.FullName);
            GC.Collect();
        }

        public IEnumerable<string> GetDetailedErrorMessages()
        {
            var errorDiagnostics = lastEmitResult.Diagnostics.Where(diagnostic =>
                    diagnostic.IsWarningAsError ||
                    diagnostic.Severity == DiagnosticSeverity.Error);

            var errorMessages = new List<string>();
            foreach (var diag in errorDiagnostics)
            {
                errorMessages.Add($"{diag.Location} {diag.Id}: {diag.GetMessage()}");
            }
            return errorMessages;
        }

        public IEnumerable<string> GetErrorMessages()
        {
            var errorDiagnostics = lastEmitResult.Diagnostics.Where(diagnostic =>
                    diagnostic.IsWarningAsError ||
                    diagnostic.Severity == DiagnosticSeverity.Error);

            var errorMessages = new List<string>();
            foreach (var diag in errorDiagnostics)
            {
                errorMessages.Add(diag.GetMessage());
            }
            return errorMessages;
        }
    }
}
