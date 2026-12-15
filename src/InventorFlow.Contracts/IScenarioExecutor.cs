namespace InventorFlow.Contracts
{
    /// <summary>
    /// Strategy interface for executing a specific scenario engine type.
    /// </summary>
    public interface IScenarioExecutor
    {
        ScenarioEngineType EngineType { get; }
        bool CanHandle(ScenarioRecord scenario);
        ScenarioRunResult Execute(ScenarioRecord scenario, ScenarioExecutionContext context);
    }
}
