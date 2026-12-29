using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BugHunt;

/// <summary>Makes a process started here refuse to be looked into, as a protected game does.</summary>
public static class LockedProcess
{
    public static void Lock(Process process)
    {
        // Everyone may only wait for it, end it and ask the little anyone can (PROCESS_QUERY_LIMITED_INFORMATION).
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor("D:(A;;0x101001;;;WD)", 1, out IntPtr rules, IntPtr.Zero))
            throw new Win32Exception();
        try
        {
            if (!SetKernelObjectSecurity(process.Handle, 4, rules))   // DACL_SECURITY_INFORMATION
                throw new Win32Exception();
        }
        finally { Marshal.FreeHGlobal(rules); }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string text, uint revision, out IntPtr descriptor, IntPtr size);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetKernelObjectSecurity(IntPtr handle, uint what, IntPtr descriptor);
}
