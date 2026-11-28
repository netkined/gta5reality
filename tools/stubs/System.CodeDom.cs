// ============================================================================
//  COMPILE-TIME ONLY — System.CodeDom shim (never shipped to the game)
//  Provides the minimal surface used by ScriptHookVDotNet core (on-the-fly
//  script compilation + in-game console) so the API sources compile offline.
//  All methods throw if ever called; they are never called by this repo.
// ============================================================================
using System;
using System.Collections;
using System.Collections.Specialized;
using System.Reflection;

[assembly: AssemblyVersion("4.0.3.0")]
[assembly: AssemblyFileVersion("4.0.3.0")]
[assembly: AssemblyTitle("COMPILE-TIME SHIM: System.CodeDom")]

namespace System.CodeDom.Compiler
{
    public class CompilerParameters
    {
        private readonly StringCollection _referencedAssemblies;
        public CompilerParameters()
        {
            _referencedAssemblies = new StringCollection();
            CompilerOptions = string.Empty;
        }

        public bool GenerateInMemory { get; set; }
        public bool IncludeDebugInformation { get; set; }
        public string CompilerOptions { get; set; }
        public bool GenerateExecutable { get; set; }
        public string OutputAssembly { get; set; }
        public StringCollection ReferencedAssemblies => _referencedAssemblies;
    }

    public sealed class CompilerError
    {
        public CompilerError() { }
        public int Line { get; set; }
        public int Column { get; set; }
        public string ErrorNumber { get; set; }
        public string ErrorText { get; set; }
        public bool IsWarning { get; set; }
        public string FileName { get; set; }
        public override string ToString() => $"{FileName}({Line},{Column}): {ErrorText}";
    }

    public sealed class CompilerErrorCollection : IEnumerable
    {
        private readonly System.Collections.Generic.List<CompilerError> _errors = new System.Collections.Generic.List<CompilerError>();

        public CompilerErrorCollection() { }
        public CompilerErrorCollection(CompilerError[] value) { if (value != null) _errors.AddRange(value); }

        public int Count => _errors.Count;
        public bool HasErrors => _errors.Exists(e => !e.IsWarning);
        public bool HasWarnings => _errors.Exists(e => e.IsWarning);

        public CompilerError this[int index]
        {
            get => _errors[index];
            set => _errors[index] = value;
        }

        public int Add(CompilerError value) { _errors.Add(value); return _errors.Count - 1; }
        public void AddRange(CompilerError[] value) => _errors.AddRange(value);
        public void Clear() => _errors.Clear();
        public bool Contains(CompilerError value) => _errors.Contains(value);
        public void CopyTo(CompilerError[] array, int index) => _errors.CopyTo(array, index);
        public IEnumerator GetEnumerator() => _errors.GetEnumerator();
    }

    public class CompilerResults
    {
        public CompilerResults(string outputName)
        {
            OutputAssembly = outputName;
            Errors = new CompilerErrorCollection();
        }

        public string OutputAssembly { get; set; }
        public Assembly CompiledAssembly { get; set; }
        public CompilerErrorCollection Errors { get; }
        public object Evidence { get; set; }
        public string PathToAssembly { get; set; }
    }

    public abstract class CodeDomProvider
    {
        public virtual string FileExtension => string.Empty;
        public virtual CompilerResults CompileAssemblyFromFile(CompilerParameters options, params string[] fileNames)
            => throw new NotImplementedException("System.CodeDom compile-time shim; not for execution.");
        public virtual CompilerResults CompileAssemblyFromSource(CompilerParameters options, params string[] sources)
            => throw new NotImplementedException("System.CodeDom compile-time shim; not for execution.");
    }
}

namespace Microsoft.CSharp
{
    public class CSharpCodeProvider : System.CodeDom.Compiler.CodeDomProvider
    {
        public override string FileExtension => ".cs";
    }
}

namespace Microsoft.VisualBasic
{
    public class VBCodeProvider : System.CodeDom.Compiler.CodeDomProvider
    {
        public override string FileExtension => ".vb";
    }
}
