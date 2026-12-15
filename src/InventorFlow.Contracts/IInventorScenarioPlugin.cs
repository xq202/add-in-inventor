namespace InventorFlow.Contracts
{
    /// <summary>
    /// Public interface implemented by compiled .dll plugin scenarios or full C# script classes.
    /// </summary>
    public interface IInventorScenarioPlugin
    {
        string Name { get; }
        void Execute(ScenarioExecutionContext context);
    }
}
