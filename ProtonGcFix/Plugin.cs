using System;
using System.Collections;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace ProtonGcFix
{
    [BepInPlugin("familytime.protongcfix", "Proton GC Fix", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        const int PatchRva = 0x4E5D1D;
        const uint PageExecuteRead = 0x20;
        const uint PageExecuteReadWrite = 0x40;

        static readonly byte[] Expected =
        {
            0x48, 0x8B, 0xD5,
            0x48, 0x8D, 0x0D, 0x79, 0x1B, 0x09, 0x00,
            0xFF, 0x15, 0x33, 0x43, 0x25, 0x00,
            0x4C, 0x8B, 0xF3,
        };

        static readonly byte[] Replacement =
        {
            0x48, 0x8B, 0xEE,
            0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90,
            0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90,
            0x90, 0x90,
        };

        bool patched;

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr GetModuleHandle(string moduleName);

        [DllImport("kernel32", SetLastError = true)]
        static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);

        [DllImport("kernel32", SetLastError = true)]
        static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);

        [DllImport("kernel32")]
        static extern IntPtr GetCurrentProcess();

        [DllImport("mono-2.0-bdwgc.dll")]
        static extern int mono_unity_gc_is_disabled();

        void Awake()
        {
            ConfigEntry<bool> apply = Config.Bind("General", "Enabled", true, "Patch mono-2.0-bdwgc.dll on startup.");
            if (!apply.Value)
                Logger.LogWarning("patch disabled");
            else if (TryPatch())
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            StartCoroutine(WatchHeap());
        }

        bool TryPatch()
        {
            IntPtr module = GetModuleHandle("mono-2.0-bdwgc.dll");
            if (module == IntPtr.Zero)
            {
                Logger.LogError("mono-2.0-bdwgc.dll is not loaded");
                return false;
            }

            IntPtr site = new IntPtr(module.ToInt64() + PatchRva);
            byte[] actual = new byte[Expected.Length];
            Marshal.Copy(site, actual, 0, actual.Length);

            if (Same(actual, Replacement))
            {
                Logger.LogInfo("already patched at " + site.ToString("X"));
                patched = true;
                return true;
            }

            if (!Same(actual, Expected))
            {
                Logger.LogError("pattern mismatch at " + site.ToString("X") + ": " + Hex(actual));
                return false;
            }

            uint oldProtect;
            if (!VirtualProtect(site, (UIntPtr)Replacement.Length, PageExecuteReadWrite, out oldProtect))
            {
                Logger.LogError("VirtualProtect failed (" + Marshal.GetLastWin32Error() + ")");
                return false;
            }

            Marshal.Copy(Replacement, 0, site, Replacement.Length);
            uint ignored;
            VirtualProtect(site, (UIntPtr)Replacement.Length, oldProtect == 0 ? PageExecuteRead : oldProtect, out ignored);
            FlushInstructionCache(GetCurrentProcess(), site, (UIntPtr)Replacement.Length);

            Marshal.Copy(site, actual, 0, actual.Length);
            if (!Same(actual, Replacement))
            {
                Logger.LogError("write failed at " + site.ToString("X") + ": " + Hex(actual));
                return false;
            }

            Logger.LogInfo("patched at " + site.ToString("X"));
            patched = true;
            return true;
        }

        IEnumerator WatchHeap()
        {
            long previousBytes = GC.GetTotalMemory(false);
            int previousCollections = GC.CollectionCount(0);
            while (true)
            {
                yield return new WaitForSeconds(30f);

                long bytes = GC.GetTotalMemory(false);
                int collections = GC.CollectionCount(0);
                int disabled = -1;
                try
                {
                    disabled = mono_unity_gc_is_disabled();
                }
                catch (Exception ex)
                {
                    Logger.LogWarning(ex.Message);
                }

                long delta = (bytes - previousBytes) / (1024 * 1024);
                Logger.LogInfo(
                    "managed " + (bytes / (1024 * 1024)) + " MiB (" + (delta >= 0 ? "+" : "") + delta + " MiB), " +
                    "collections " + collections + " (+" + (collections - previousCollections) + "), " +
                    "gc_disabled=" + disabled + ", patch=" + (patched ? "on" : "off"));

                previousBytes = bytes;
                previousCollections = collections;
            }
        }

        static bool Same(byte[] left, byte[] right)
        {
            if (left.Length != right.Length)
                return false;
            for (int i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                    return false;
            }
            return true;
        }

        static string Hex(byte[] bytes)
        {
            char[] hex = new char[bytes.Length * 2];
            const string digits = "0123456789ABCDEF";
            for (int i = 0; i < bytes.Length; i++)
            {
                hex[i * 2] = digits[bytes[i] >> 4];
                hex[i * 2 + 1] = digits[bytes[i] & 0xF];
            }
            return new string(hex);
        }
    }
}
