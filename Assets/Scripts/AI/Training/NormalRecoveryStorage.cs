using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Goryujin.AI
{
    public enum NormalSafeWritePoint
    {
        AfterTemporaryWrite,
        AfterBackupCreated,
        AfterReplacement,
        AfterVerification,
    }

    public sealed class NormalFileLease : IDisposable
    {
        private readonly string lockPath;
        private FileStream stream;

        internal NormalFileLease(string targetPath)
        {
            lockPath = targetPath + ".lock";
            string directory = Path.GetDirectoryName(Path.GetFullPath(lockPath));
            Directory.CreateDirectory(directory);
            stream = new FileStream(lockPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            byte[] marker = Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("N"));
            stream.Write(marker, 0, marker.Length);
            stream.Flush(true);
        }

        public void Dispose()
        {
            if (stream == null)
            {
                return;
            }
            stream.Dispose();
            stream = null;
            try
            {
                File.Delete(lockPath);
            }
            catch (IOException)
            {
                // A stale lock is intentionally visible and blocks automatic continuation.
            }
        }
    }

    public static class NormalSafeFileStore
    {
        private const string Magic = "GORYUJIN-NORMAL-SAFE-V1";

        public static NormalFileLease AcquireLease(string targetPath)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                throw new ArgumentException("保存先は必須です。", nameof(targetPath));
            }
            return new NormalFileLease(Path.GetFullPath(targetPath));
        }

        public static string WriteNewEnvelope(
            string targetPath,
            string payload,
            Action<NormalSafeWritePoint> fault = null)
        {
            targetPath = Path.GetFullPath(targetPath);
            using (AcquireLease(targetPath))
            {
                if (File.Exists(targetPath))
                {
                    throw new IOException("既存の確定ファイルは上書きできません。");
                }
                string tempPath = CreateTempPath(targetPath);
                try
                {
                    WriteAndFlush(tempPath, EncodeEnvelope(payload));
                    ReadEnvelope(tempPath);
                    fault?.Invoke(NormalSafeWritePoint.AfterTemporaryWrite);
                    File.Move(tempPath, targetPath);
                    string verified = ReadEnvelope(targetPath);
                    fault?.Invoke(NormalSafeWritePoint.AfterVerification);
                    return NormalRecoveryHash.Text(verified);
                }
                catch
                {
                    TryDelete(tempPath);
                    throw;
                }
            }
        }

        public static string ReplaceEnvelope(
            string targetPath,
            string payload,
            string expectedCurrentFileSha256,
            string backupDirectory,
            Action<NormalSafeWritePoint> fault = null)
        {
            targetPath = Path.GetFullPath(targetPath);
            backupDirectory = Path.GetFullPath(backupDirectory);
            using (AcquireLease(targetPath))
            {
                if (!File.Exists(targetPath))
                {
                    throw new FileNotFoundException("置換対象がありません。", targetPath);
                }
                string currentSha = FileSha256(targetPath);
                if (!string.Equals(currentSha, expectedCurrentFileSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("置換前SHA-256が一致しません。");
                }

                Directory.CreateDirectory(backupDirectory);
                string backupPath = Path.Combine(backupDirectory, Path.GetFileName(targetPath) + "." + currentSha + ".bak");
                if (!File.Exists(backupPath))
                {
                    File.Copy(targetPath, backupPath, false);
                }
                if (!string.Equals(FileSha256(backupPath), currentSha, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("バックアップのSHA-256が一致しません。");
                }
                fault?.Invoke(NormalSafeWritePoint.AfterBackupCreated);

                string tempPath = CreateTempPath(targetPath);
                bool replaced = false;
                try
                {
                    WriteAndFlush(tempPath, EncodeEnvelope(payload));
                    ReadEnvelope(tempPath);
                    fault?.Invoke(NormalSafeWritePoint.AfterTemporaryWrite);
                    File.Replace(tempPath, targetPath, null, true);
                    replaced = true;
                    fault?.Invoke(NormalSafeWritePoint.AfterReplacement);
                    string verified = ReadEnvelope(targetPath);
                    fault?.Invoke(NormalSafeWritePoint.AfterVerification);
                    return NormalRecoveryHash.Text(verified);
                }
                catch
                {
                    TryDelete(tempPath);
                    if (replaced)
                    {
                        File.Copy(backupPath, targetPath, true);
                    }
                    throw;
                }
            }
        }

        public static string ReadEnvelope(string path)
        {
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            if (lines.Length != 3 || !string.Equals(lines[0], Magic, StringComparison.Ordinal))
            {
                throw new InvalidDataException("安全保存ファイルの形式が不正です。");
            }
            byte[] payloadBytes;
            try
            {
                payloadBytes = Convert.FromBase64String(lines[2]);
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException("保存内容が破損しています。", ex);
            }
            string actualSha = BytesSha256(payloadBytes);
            if (!string.Equals(actualSha, lines[1], StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("保存内容のSHA-256が一致しません。");
            }
            return Encoding.UTF8.GetString(payloadBytes);
        }

        public static string FileSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                return BytesToHex(sha.ComputeHash(stream));
            }
        }

        internal static void WriteRawAtomic(string targetPath, byte[] content)
        {
            string tempPath = CreateTempPath(targetPath);
            try
            {
                using (FileStream stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(content, 0, content.Length);
                    stream.Flush(true);
                }
                File.Replace(tempPath, targetPath, null, true);
            }
            finally
            {
                TryDelete(tempPath);
            }
        }

        private static string EncodeEnvelope(string payload)
        {
            if (payload == null)
            {
                throw new ArgumentNullException(nameof(payload));
            }
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            return Magic + "\n" + BytesSha256(bytes) + "\n" + Convert.ToBase64String(bytes) + "\n";
        }

        private static void WriteAndFlush(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            byte[] bytes = new UTF8Encoding(false).GetBytes(content);
            using (FileStream stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
        }

        private static string CreateTempPath(string targetPath)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(targetPath));
            Directory.CreateDirectory(directory);
            return Path.Combine(directory, "." + Path.GetFileName(targetPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        }

        private static string BytesSha256(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return BytesToHex(sha.ComputeHash(bytes));
            }
        }

        private static string BytesToHex(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", string.Empty);
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
                // Remaining temp files are never accepted as confirmed state.
            }
        }
    }

    public sealed class NormalPlannedFileUpdate
    {
        public string Role { get; }
        public string TargetPath { get; }
        public string PreparedPath { get; }
        public string BeforeSha256 { get; }
        public string AfterSha256 { get; }

        public NormalPlannedFileUpdate(string role, string targetPath, string preparedPath)
            : this(role, targetPath, preparedPath, null, null)
        {
        }

        private NormalPlannedFileUpdate(
            string role,
            string targetPath,
            string preparedPath,
            string recordedBeforeSha256,
            string recordedAfterSha256)
        {
            if (string.IsNullOrWhiteSpace(role))
            {
                throw new ArgumentException("roleは必須です。", nameof(role));
            }
            Role = role.Trim();
            TargetPath = Path.GetFullPath(targetPath);
            PreparedPath = Path.GetFullPath(preparedPath);
            if (recordedBeforeSha256 == null && (!File.Exists(TargetPath) || !File.Exists(PreparedPath)))
            {
                throw new FileNotFoundException("更新対象または準備済みファイルがありません。");
            }
            BeforeSha256 = recordedBeforeSha256 ?? NormalSafeFileStore.FileSha256(TargetPath);
            AfterSha256 = recordedAfterSha256 ?? NormalSafeFileStore.FileSha256(PreparedPath);
            if (!NormalManagedModelRecord.IsSha256(BeforeSha256) || !NormalManagedModelRecord.IsSha256(AfterSha256))
            {
                throw new InvalidDataException("更新計画のSHA-256が不正です。");
            }
        }

        internal static NormalPlannedFileUpdate FromJournal(
            string role,
            string targetPath,
            string preparedPath,
            string beforeSha256,
            string afterSha256)
        {
            return new NormalPlannedFileUpdate(
                role,
                targetPath,
                preparedPath,
                beforeSha256.ToUpperInvariant(),
                afterSha256.ToUpperInvariant());
        }
    }

    public sealed class NormalTransactionBinding
    {
        public string TransactionId { get; }
        public string CompletionId { get; }
        public string IterationId { get; }
        public string DecisionSha256 { get; }
        public string IntentDigest { get; }
        public string AfterSetDigest { get; }

        public NormalTransactionBinding(
            string transactionId,
            string completionId,
            string iterationId,
            string decisionSha256,
            string intentDigest,
            string afterSetDigest)
        {
            TransactionId = RequireText(transactionId, nameof(transactionId));
            CompletionId = RequireText(completionId, nameof(completionId));
            IterationId = RequireText(iterationId, nameof(iterationId));
            DecisionSha256 = RequireSha(decisionSha256, nameof(decisionSha256));
            IntentDigest = RequireSha(intentDigest, nameof(intentDigest));
            AfterSetDigest = RequireSha(afterSetDigest, nameof(afterSetDigest));
        }

        public static string ComputeAfterSetDigest(IReadOnlyList<NormalPlannedFileUpdate> updates)
        {
            if (updates == null || updates.Count == 0)
                throw new ArgumentException("更新対象が必要です。", nameof(updates));
            string canonical = string.Join("\n", updates
                .OrderBy(x => x.Role, StringComparer.Ordinal)
                .ThenBy(x => x.TargetPath, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.Role + "\t" + Path.GetFullPath(x.TargetPath) + "\t" + x.AfterSha256));
            using (SHA256 sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(canonical)))
                    .Replace("-", string.Empty);
            }
        }

        internal string Serialize()
        {
            return B64(TransactionId) + "\t" + B64(CompletionId) + "\t" + B64(IterationId)
                + "\t" + DecisionSha256 + "\t" + IntentDigest + "\t" + AfterSetDigest;
        }

        internal static NormalTransactionBinding Parse(string value)
        {
            string[] fields = (value ?? string.Empty).Split('\t');
            if (fields.Length != 6) throw new InvalidDataException("transaction bindingが破損しています。");
            return new NormalTransactionBinding(
                FromB64(fields[0]), FromB64(fields[1]), FromB64(fields[2]),
                fields[3], fields[4], fields[5]);
        }

        private static string RequireText(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException(name + "は必須です。", name);
            return value.Trim();
        }

        private static string RequireSha(string value, string name)
        {
            string result = RequireText(value, name).ToUpperInvariant();
            if (!NormalManagedModelRecord.IsSha256(result))
                throw new ArgumentException(name + "はSHA-256である必要があります。", name);
            return result;
        }

        private static string B64(string value) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

        private static string FromB64(string value)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(value)); }
            catch (FormatException ex) { throw new InvalidDataException("transaction bindingが破損しています。", ex); }
        }
    }

    public enum NormalTransactionFaultPoint
    {
        AfterJournalPrepared,
        AfterFileReplaced,
        AfterAllVerified,
    }

    public enum NormalTransactionRecoveryFaultPoint
    {
        AfterBackupRestored,
        AfterAllBackupsRestored,
    }

    public sealed class NormalSimulatedCrashException : Exception
    {
        public NormalSimulatedCrashException(string message) : base(message) { }
    }

    public enum NormalTransactionRecoveryResult
    {
        Committed,
        RolledBack,
    }

    public sealed class NormalMultiFileUpdateCoordinator
    {
        private readonly string journalRoot;

        public NormalMultiFileUpdateCoordinator(string journalRoot)
        {
            this.journalRoot = Path.GetFullPath(journalRoot);
            Directory.CreateDirectory(this.journalRoot);
        }

        public void Execute(
            string transactionId,
            IReadOnlyList<NormalPlannedFileUpdate> updates,
            Action<NormalTransactionFaultPoint, int> fault = null)
        {
            Execute(transactionId, updates, null, fault);
        }

        public void Execute(
            string transactionId,
            IReadOnlyList<NormalPlannedFileUpdate> updates,
            NormalTransactionBinding binding,
            Action<NormalTransactionFaultPoint, int> fault = null)
        {
            ValidateTransactionId(transactionId);
            ValidateUpdates(updates);
            if (binding != null)
            {
                if (!string.Equals(binding.TransactionId, transactionId, StringComparison.Ordinal))
                    throw new InvalidOperationException("bindingのtransaction IDが一致しません。");
                string digest = NormalTransactionBinding.ComputeAfterSetDigest(updates);
                if (!string.Equals(binding.AfterSetDigest, digest, StringComparison.Ordinal))
                    throw new InvalidOperationException("bindingの更新後ファイル集合digestが一致しません。");
            }
            string transactionDirectory = Path.Combine(journalRoot, transactionId);
            if (Directory.Exists(transactionDirectory))
            {
                throw new IOException("同一トランザクションIDは再利用できません。");
            }
            Directory.CreateDirectory(transactionDirectory);
            string backupDirectory = Path.Combine(transactionDirectory, "backups");
            Directory.CreateDirectory(backupDirectory);

            using (NormalSafeFileStore.AcquireLease(Path.Combine(journalRoot, "transaction")))
            {
                for (int index = 0; index < updates.Count; index++)
                {
                    NormalPlannedFileUpdate update = updates[index];
                    if (!string.Equals(NormalSafeFileStore.FileSha256(update.TargetPath), update.BeforeSha256, StringComparison.Ordinal))
                    {
                        throw new InvalidDataException("更新前ファイルが計画作成後に変更されています。");
                    }
                    File.Copy(update.TargetPath, BackupPath(backupDirectory, index), false);
                }
                NormalSafeFileStore.WriteNewEnvelope(
                    Path.Combine(transactionDirectory, "plan.safe"),
                    Serialize(updates));
                if (binding != null)
                {
                    NormalSafeFileStore.WriteNewEnvelope(
                        Path.Combine(transactionDirectory, "binding.safe"),
                        binding.Serialize());
                }
                NormalSafeFileStore.WriteNewEnvelope(
                    Path.Combine(transactionDirectory, "state.safe"),
                    "Prepared");
                fault?.Invoke(NormalTransactionFaultPoint.AfterJournalPrepared, -1);

                try
                {
                    for (int index = 0; index < updates.Count; index++)
                    {
                        NormalPlannedFileUpdate update = updates[index];
                        byte[] prepared = File.ReadAllBytes(update.PreparedPath);
                        NormalSafeFileStore.WriteRawAtomic(update.TargetPath, prepared);
                        if (!string.Equals(NormalSafeFileStore.FileSha256(update.TargetPath), update.AfterSha256, StringComparison.Ordinal))
                        {
                            throw new InvalidDataException("更新後SHA-256が一致しません。");
                        }
                        fault?.Invoke(NormalTransactionFaultPoint.AfterFileReplaced, index);
                    }
                    fault?.Invoke(NormalTransactionFaultPoint.AfterAllVerified, updates.Count);
                    ReplaceState(transactionDirectory, "Committed");
                }
                catch (NormalSimulatedCrashException)
                {
                    throw;
                }
                catch
                {
                    RestoreBackups(updates, backupDirectory);
                    ReplaceState(transactionDirectory, "RolledBack");
                    throw;
                }
            }
        }

        public NormalTransactionRecoveryResult Recover(string transactionId)
        {
            return Recover(transactionId, null);
        }

        public NormalTransactionRecoveryResult Recover(
            string transactionId,
            Action<NormalTransactionRecoveryFaultPoint, int> recoveryFault)
        {
            ValidateTransactionId(transactionId);
            string transactionDirectory = Path.Combine(journalRoot, transactionId);
            string statePath = Path.Combine(transactionDirectory, "state.safe");
            string state = NormalSafeFileStore.ReadEnvelope(statePath);
            IReadOnlyList<NormalPlannedFileUpdate> updates = Deserialize(
                NormalSafeFileStore.ReadEnvelope(Path.Combine(transactionDirectory, "plan.safe")));
            string bindingPath = Path.Combine(transactionDirectory, "binding.safe");
            if (File.Exists(bindingPath))
            {
                NormalTransactionBinding binding = NormalTransactionBinding.Parse(
                    NormalSafeFileStore.ReadEnvelope(bindingPath));
                if (!string.Equals(binding.TransactionId, transactionId, StringComparison.Ordinal)
                    || !string.Equals(
                        binding.AfterSetDigest,
                        NormalTransactionBinding.ComputeAfterSetDigest(updates),
                        StringComparison.Ordinal))
                    throw new InvalidDataException("transaction bindingと更新計画が一致しません。");
            }
            string backupDirectory = Path.Combine(transactionDirectory, "backups");

            using (NormalSafeFileStore.AcquireLease(Path.Combine(journalRoot, "transaction")))
            {
                if (string.Equals(state, "Committed", StringComparison.Ordinal))
                {
                    RequireAll(updates, true);
                    return NormalTransactionRecoveryResult.Committed;
                }
                if (string.Equals(state, "RolledBack", StringComparison.Ordinal))
                {
                    RequireAll(updates, false);
                    return NormalTransactionRecoveryResult.RolledBack;
                }

                bool allAfter = updates.All(item =>
                    File.Exists(item.TargetPath) &&
                    string.Equals(NormalSafeFileStore.FileSha256(item.TargetPath), item.AfterSha256, StringComparison.Ordinal));
                if (allAfter)
                {
                    ReplaceState(transactionDirectory, "Committed");
                    return NormalTransactionRecoveryResult.Committed;
                }

                RestoreBackups(updates, backupDirectory, recoveryFault);
                RequireAll(updates, false);
                ReplaceState(transactionDirectory, "RolledBack");
                return NormalTransactionRecoveryResult.RolledBack;
            }
        }

        private static void ValidateUpdates(IReadOnlyList<NormalPlannedFileUpdate> updates)
        {
            if (updates == null || updates.Count == 0)
            {
                throw new ArgumentException("更新対象が必要です。", nameof(updates));
            }
            if (updates.Select(item => item.TargetPath).Distinct(StringComparer.OrdinalIgnoreCase).Count() != updates.Count)
            {
                throw new InvalidOperationException("更新対象パスが重複しています。");
            }
        }

        private static void ValidateTransactionId(string transactionId)
        {
            if (string.IsNullOrWhiteSpace(transactionId) || transactionId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new ArgumentException("transactionIdが不正です。", nameof(transactionId));
            }
        }

        private static string Serialize(IReadOnlyList<NormalPlannedFileUpdate> updates)
        {
            StringBuilder builder = new StringBuilder();
            foreach (NormalPlannedFileUpdate update in updates)
            {
                builder.Append(B64(update.Role)).Append('\t')
                    .Append(B64(update.TargetPath)).Append('\t')
                    .Append(B64(update.PreparedPath)).Append('\t')
                    .Append(update.BeforeSha256).Append('\t')
                    .Append(update.AfterSha256).Append('\n');
            }
            return builder.ToString();
        }

        private static IReadOnlyList<NormalPlannedFileUpdate> Deserialize(string text)
        {
            List<NormalPlannedFileUpdate> result = new List<NormalPlannedFileUpdate>();
            foreach (string line in text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] fields = line.Split('\t');
                if (fields.Length != 5)
                {
                    throw new InvalidDataException("更新計画が破損しています。");
                }
                NormalPlannedFileUpdate update = NormalPlannedFileUpdate.FromJournal(
                    FromB64(fields[0]), FromB64(fields[1]), FromB64(fields[2]), fields[3], fields[4]);
                result.Add(update);
            }
            return result;
        }

        public NormalTransactionBinding ReadBinding(string transactionId)
        {
            ValidateTransactionId(transactionId);
            string path = Path.Combine(journalRoot, transactionId, "binding.safe");
            if (!File.Exists(path)) throw new FileNotFoundException("transaction bindingがありません。", path);
            NormalTransactionBinding value = NormalTransactionBinding.Parse(NormalSafeFileStore.ReadEnvelope(path));
            if (!string.Equals(value.TransactionId, transactionId, StringComparison.Ordinal))
                throw new InvalidDataException("transaction bindingのIDが一致しません。");
            return value;
        }

        private static void RestoreBackups(
            IReadOnlyList<NormalPlannedFileUpdate> updates,
            string backupDirectory,
            Action<NormalTransactionRecoveryFaultPoint, int> recoveryFault = null)
        {
            for (int index = 0; index < updates.Count; index++)
            {
                string backupPath = BackupPath(backupDirectory, index);
                if (!File.Exists(backupPath) ||
                    !string.Equals(NormalSafeFileStore.FileSha256(backupPath), updates[index].BeforeSha256, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("復元用バックアップがありません、または破損しています。");
                }
                File.Copy(backupPath, updates[index].TargetPath, true);
                recoveryFault?.Invoke(NormalTransactionRecoveryFaultPoint.AfterBackupRestored, index);
            }
            recoveryFault?.Invoke(NormalTransactionRecoveryFaultPoint.AfterAllBackupsRestored, updates.Count);
        }

        private static void RequireAll(IReadOnlyList<NormalPlannedFileUpdate> updates, bool after)
        {
            foreach (NormalPlannedFileUpdate update in updates)
            {
                string expected = after ? update.AfterSha256 : update.BeforeSha256;
                if (!File.Exists(update.TargetPath) ||
                    !string.Equals(NormalSafeFileStore.FileSha256(update.TargetPath), expected, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("複数ファイルが異なる世代の状態です。自動再開できません。");
                }
            }
        }

        private static void ReplaceState(string transactionDirectory, string state)
        {
            string statePath = Path.Combine(transactionDirectory, "state.safe");
            NormalSafeFileStore.ReplaceEnvelope(
                statePath,
                state,
                NormalSafeFileStore.FileSha256(statePath),
                Path.Combine(transactionDirectory, "state-backups"));
        }

        private static string BackupPath(string backupDirectory, int index)
        {
            return Path.Combine(backupDirectory, index.ToString("D4", CultureInfo.InvariantCulture) + ".bak");
        }

        private static string B64(string value)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        }

        private static string FromB64(string value)
        {
            try
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(value));
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException("更新計画のBase64が不正です。", ex);
            }
        }
    }
}
