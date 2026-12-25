namespace BettererNet;

/// <summary>Tells somebody how a run goes.</summary>
internal interface IBettererReporter
{
    /// <summary>Called after each test.</summary>
    void ReportRun(BettererRunSummary run)
    {
    }

    /// <summary>Called at the end.</summary>
    void ReportSuite(BettererSuiteSummary suite);
}
