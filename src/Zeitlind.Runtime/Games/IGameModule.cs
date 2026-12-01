using Zeitlind.Core.Achievements;
using Zeitlind.Protocol.Metadata;

namespace Zeitlind.Runtime.Games;

internal interface IGameModule
{
    GameDescriptor Descriptor { get; }

    string ValidateInstallation(string executablePath);

    IGameCaptureAdapter CreateCaptureAdapter(AchievementCatalog catalog, string gameVersion);

    (string Content, int? FilteredRecordCount, string Detail) CreateExport(
        ExportTarget target,
        AchievementSnapshot snapshot,
        ulong? uid,
        AchievementCatalog catalog
    );
}
