using System.ComponentModel;
using System.Reflection;
using System.Security;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using Zeitlind.Runtime.Games;

namespace Zeitlind.Runtime.Infrastructure;

internal static class EmbeddedHook
{
    private const string StagingDirectoryPrefix = "Zeitlind-hook-";
    private const string AdministratorOnlyDirectorySddl = "O:BAG:SYD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)";

    public static ExtractedHook? TryExtract(IGameModule module)
    {
        var resourceName = module.Descriptor.HookResourceName;
        var assembly = Assembly.GetExecutingAssembly();
        using var source = assembly.GetManifestResourceStream(resourceName);
        if (source is null)
        {
            return null;
        }

        var data = ReadAllBytes(source);
        var digest = Convert.ToHexString(SHA256.HashData(data));
        var directory = CreateProtectedStagingDirectory();
        var destination = Path.Combine(directory, Path.GetFileName(resourceName));
        var directoryHandle = OpenAndLockDirectory(directory);
        FileStream? fileLock = null;
        var fileCreated = false;

        try
        {
            using (
                var output = new FileStream(
                    destination,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 4096,
                    FileOptions.WriteThrough
                )
            )
            {
                fileCreated = true;
                output.Write(data);
                output.Flush(flushToDisk: true);
            }

            fileLock = File.Open(destination, FileMode.Open, FileAccess.Read, FileShare.Read);
            var stagedDigest = Convert.ToHexString(SHA256.HashData(fileLock));
            fileLock.Position = 0;
            if (!string.Equals(stagedDigest, digest, StringComparison.Ordinal))
            {
                throw new InvalidDataException("写入临时 Hook DLL 后校验失败");
            }

            ApplicationLog.WriteInfo($"Hook 临时文件：{destination}");
            ApplicationLog.WriteDebug(
                $"Hook 资源：{data.Length} bytes；SHA-256 {digest}；已写入本次运行专用的受保护目录"
            );

            return new ExtractedHook(destination, fileLock, directoryHandle);
        }
        catch
        {
            Cleanup(directoryHandle, fileLock, fileCreated ? destination : null);
            throw;
        }
    }

    private static string CreateProtectedStagingDirectory()
    {
        if (
            !NativeMethods.ConvertStringSecurityDescriptorToSecurityDescriptor(
                AdministratorOnlyDirectorySddl,
                NativeMethods.SddlRevision1,
                out var securityDescriptor,
                out _
            )
        )
        {
            throw SuspendedGameProcess.NewWin32Exception("无法创建 Hook 临时目录安全描述符");
        }

        try
        {
            var securityAttributes = new NativeMethods.SecurityAttributes
            {
                Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.SecurityAttributes>(),
                SecurityDescriptor = securityDescriptor,
                InheritHandle = 0,
            };

            for (var attempt = 0; attempt < 10; attempt++)
            {
                var directory = Path.Combine(Path.GetTempPath(), StagingDirectoryPrefix + Guid.NewGuid().ToString("N"));
                if (NativeMethods.CreateDirectory(directory, ref securityAttributes))
                {
                    return directory;
                }

                var error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                if (error is not NativeMethods.ErrorAlreadyExists and not NativeMethods.ErrorFileExists)
                {
                    throw new Win32Exception(error, "无法创建受保护的 Hook 临时目录");
                }
            }

            throw new IOException("无法为 Hook DLL 创建唯一的临时目录");
        }
        finally
        {
            _ = NativeMethods.LocalFree(securityDescriptor);
        }
    }

    private static SafeFileHandle OpenAndLockDirectory(string directory)
    {
        var handle = NativeMethods.CreateFile(
            directory,
            NativeMethods.FileListDirectory | NativeMethods.FileReadAttributes | NativeMethods.DeleteAccess,
            NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
            securityAttributes: 0,
            NativeMethods.OpenExisting,
            NativeMethods.FileFlagBackupSemantics | NativeMethods.FileFlagOpenReparsePoint,
            templateFile: 0
        );
        if (handle.IsInvalid)
        {
            throw SuspendedGameProcess.NewWin32Exception("无法锁定 Hook 临时目录");
        }

        try
        {
            const FileAttributes mask = FileAttributes.Directory | FileAttributes.ReparsePoint;
            if ((File.GetAttributes(handle) & mask) != FileAttributes.Directory)
            {
                throw new IOException("Hook 临时目录必须是普通目录，不能是重解析点");
            }

            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static void Cleanup(SafeFileHandle directoryHandle, FileStream? fileLock, string? createdPath)
    {
        using (directoryHandle)
        {
            try
            {
                fileLock?.Dispose();
                if (createdPath is not null)
                {
                    File.Delete(createdPath);
                }

                // Delete the empty directory through the locked handle, without reopening its path.
                byte delete = 1;
                if (
                    !NativeMethods.SetFileDisposition(
                        directoryHandle,
                        NativeMethods.FileDispositionInfo,
                        in delete,
                        sizeof(byte)
                    )
                )
                {
                    ApplicationLog.WriteDebug(
                        $"删除 Hook 临时目录失败（Win32 {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}）"
                    );
                }
            }
            catch (Exception exception)
                when (exception is IOException or SecurityException or UnauthorizedAccessException)
            {
                ApplicationLog.WriteDebug($"清理 Hook 临时文件失败：{exception.Message}");
            }
        }
    }

    private static byte[] ReadAllBytes(Stream source)
    {
        using var destination = new MemoryStream();
        source.CopyTo(destination);
        return destination.ToArray();
    }

    internal sealed class ExtractedHook(string path, FileStream fileLock, SafeFileHandle directoryHandle) : IDisposable
    {
        internal string Path { get; } = path;

        public void Dispose()
        {
            if (!directoryHandle.IsClosed)
            {
                Cleanup(directoryHandle, fileLock, Path);
            }
        }
    }
}
