using System.Diagnostics;

namespace Aero.Movement
{
    internal enum DiagChannel
    {
        General,
        Ground,
        Jump,
        Climb
    }

    /// <summary>
    /// Development-build logging. Calls (and their argument expressions) are compiled only when AERO_DEV is defined, so
    /// release builds carry no diagnostic logging at all. The Ground, Jump and Climb channels follow the development
    /// build's switches in "9. Diagnostics".
    /// </summary>
    internal static class Diag
    {
        [Conditional("AERO_DEV")]
        internal static void Log(string message) => Log(DiagChannel.General, message);

        [Conditional("AERO_DEV")]
        internal static void Log(DiagChannel channel, string message)
        {
        }

        [Conditional("AERO_DEV")]
        internal static void Warn(string message)
        {
        }
    }
}
