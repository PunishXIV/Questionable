using Xunit;

namespace Questionable.Tests.AutoGen;

public sealed class PathReportFactAttribute : FactAttribute
{
    public PathReportFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(QuestPathCheckTests.ReportEnvVar)))
            Skip = $"Set {QuestPathCheckTests.ReportEnvVar} to a file path to write the path check report.";
        else if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar)) &&
                 GameDataFixture.FindInstalledSqPackDirectory() == null)
            Skip = $"No FFXIV installation found; set {GameDataFixture.GamePathEnvVar} to run this test.";
    }
}
