namespace Questionable.Controller.Steps;

internal interface IWalkFailureAware : ITaskExecutor
{
    void OnWalkFailed();
}
