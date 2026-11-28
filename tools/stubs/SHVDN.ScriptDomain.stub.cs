// ============================================================================
//  COMPILE-TIME ONLY — minimal stand-in for SHVDN.ScriptDomain
//
//  The real ScriptDomain (source/core/ScriptDomain.cs in scripthookvdotnet)
//  is built on .NET Framework AppDomain isolation (CreateDomain/shadow copy),
//  which does not exist in .NET Core. Since our offline build only needs to
//  VERIFY that sources compile (it produces a throwaway reference assembly,
//  never shipped), we exclude the real ScriptDomain.cs and provide this
//  surface-compatible stub instead.
//
//  IMPORTANT: every member here matches the usage surface of scripting_v3
//  and source/core. If SHVDN sources change, this stub must be updated.
// ============================================================================
using System;
using System.Windows.Forms;

namespace SHVDN
{
    public interface IScriptTask
    {
        void Run();
    }

    public class ScriptDomain
    {
        public string Name => "CompileTimeStub";
        public string ScriptPath => string.Empty;
        public static ScriptDomain CurrentDomain { get; private set; } = new ScriptDomain();
        public static Script ExecutingScript => CurrentDomain != null ? _executingScript : null;
        private static Script _executingScript = null; // never assigned in stub

        public Script InstantiateScript(Type scriptType) => null;
        public Script LookupScript(object scriptInstance) => null;
        public string LookupScriptFilename(Type scriptType) => string.Empty;
        public bool IsKeyPressed(Keys key) => false;
        public void PauseKeyEvents(bool pause) { }
        public void ExecuteTask(IScriptTask task) { task?.Run(); }
        public IntPtr PinString(string str) => IntPtr.Zero;
        public void Dispose() { }

        public static void HandleUnhandledException(object sender, UnhandledExceptionEventArgs args) { }
    }

    public class Console
    {
        public void PrintError(string message) { }
        public void PrintWarning(string message) { }
    }
}
