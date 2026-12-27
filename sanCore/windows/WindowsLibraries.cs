/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

namespace sanCore.windows
{
    /// <summary>Which libraries of Windows sanCore answers for.</summary>
    public static class WindowsLibraries
    {
        /// <summary>The version that programs are told: Windows 10.</summary>
        public const int Build = 19045;

        private static readonly string[] system =
        {
            "kernel32", "kernelbase", "ntdll", "user32", "advapi32", "shell32", "ole32", "oleaut32", "ws2_32", "bcrypt",
            "bcryptprimitives", "version", "shlwapi", "psapi", "winmm", "gdi32", "comctl32", "comdlg32", "userenv", "secur32",
            "crypt32", "dbghelp", "iphlpapi", "mpr", "rpcrt4", "synchronization",
        };

        /// <summary>Whether this is a library with the functions of the language C.</summary>
        public static bool IsC(string library)
            => library.StartsWith("api-ms-win-crt-") || library.StartsWith("msvcrt") || library.StartsWith("msvcr1")
                || library.StartsWith("vcruntime") || library is "ucrtbase" or "msvcr90" or "msvcr80" or "crtdll";

        public static bool Has(string library)
            => IsC(library) || library.StartsWith("api-ms-win-") || library.StartsWith("ext-ms-") || System.Array.IndexOf(system, library) >= 0;

        /// <summary>Some libraries number their functions instead of naming them.</summary>
        public static string NameOf(string library, int number) => (library, number) switch
        {
            ("oleaut32", 2) => "SysAllocString",
            ("oleaut32", 4) => "SysAllocStringLen",
            ("oleaut32", 6) => "SysFreeString",
            ("oleaut32", 7) => "SysStringLen",
            ("oleaut32", 8) => "VariantInit",
            ("oleaut32", 9) => "VariantClear",
            ("oleaut32", 10) => "VariantCopy",
            ("oleaut32", 149) => "SysStringByteLen",
            ("oleaut32", 150) => "SysAllocStringByteLen",
            _ => "#" + number,
        };
    }
}
