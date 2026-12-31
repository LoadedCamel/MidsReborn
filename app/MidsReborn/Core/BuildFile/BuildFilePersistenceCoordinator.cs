using System.Text;
using System.Windows.Forms;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;

namespace Mids_Reborn.Core.BuildFile;

public static class BuildFilePersistenceCoordinator
{
    public static bool SaveWithUserPrompts(string targetPath, string serialized, BuildFileFormat format)
    {
        return SaveWithUserPrompts(targetPath, new UTF8Encoding(false).GetBytes(serialized), format);
    }

    public static bool SaveWithUserPrompts(string targetPath, byte[] bytes, BuildFileFormat format)
    {
        var service = BuildFilePersistenceService.Instance;
        while (true)
        {
            var result = service.Save(
                targetPath,
                bytes,
                format,
                CreateContext(),
                MidsContext.Config?.BuildStorage ?? new BuildStorageSettings());
            if (result.Succeeded)
            {
                if (!string.IsNullOrWhiteSpace(result.Warning))
                {
                    MessageBox.Show(result.Warning, "Build Saved with a Warning", MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }

                return true;
            }

            if (result.Status != BuildFilePersistenceStatus.BackupRequiredFailed)
            {
                MessageBox.Show($"The build could not be saved.\r\n\r\n{result.Error}", "Save Build",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            var choice = MessageBox.Show(
                "Mids could not protect the current build with a backup, so the existing file has not been changed.\r\n\r\n" +
                $"{result.Error}\r\n\r\n" +
                "Retry: try the backup again\r\nIgnore: save this operation without a backup\r\nAbort: cancel the save",
                "Backup Required",
                MessageBoxButtons.AbortRetryIgnore,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (choice == DialogResult.Retry) continue;
            if (choice == DialogResult.Abort) return false;

            var withoutBackup = service.Save(
                targetPath,
                bytes,
                format,
                CreateContext(),
                MidsContext.Config?.BuildStorage ?? new BuildStorageSettings(),
                saveWithoutRequiredBackup: true);
            if (withoutBackup.Succeeded)
            {
                if (!string.IsNullOrWhiteSpace(withoutBackup.Warning))
                {
                    MessageBox.Show(withoutBackup.Warning, "Build Saved with a Warning", MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }

                return true;
            }

            MessageBox.Show($"The build could not be saved.\r\n\r\n{withoutBackup.Error}", "Save Build",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    public static BuildFileSaveContext CreateContext()
    {
        var character = MidsContext.Character;
        var session = DatabaseSessionManager.Instance.Current;
        return new BuildFileSaveContext
        {
            CharacterName = character?.Name ?? string.Empty,
            Archetype = character?.Archetype?.DisplayName ?? string.Empty,
            BuildIdentity = string.Join(" / ", character?.Powersets.Take(2).Select(set => set?.DisplayName ?? string.Empty) ?? []),
            DatabaseId = session.DatabaseId,
            DatabaseDisplayName = session.DisplayName,
            DatabaseProvider = session.Provider.ToString(),
            DatabaseVersion = session.Version,
            ApplicationVersion = MidsContext.AssemblyVersion
        };
    }
}
