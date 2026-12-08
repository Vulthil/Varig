namespace Varig.Runtime;

// The undo actions of a run that have not run yet, in the order the workflow added them. Every Compensation of a run
// that Varig executes shares the run's list, so a failing run can undo every step newest first, whichever Compensation
// added the undo action.
internal sealed class UndoActionList
{
    private readonly IWorkflowContext _context;
    private readonly List<UndoAction> _pending = [];
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);

    public UndoActionList(IWorkflowContext context) => _context = context;

    public bool HasPending => _pending.Count > 0;

    public void Add(UndoAction action)
    {
        WorkflowContext.ValidateName(action.Name);
        if (!Reserve(action.Name))
        {
            throw WorkflowContext.NameInUse(action.Name);
        }

        _pending.Add(action);
    }

    public async Task RunAsync(Compensation? owner, Exception? cause)
    {
        List<StepFailedException>? failures = null;
        foreach (var action in TakeNewestFirst(owner))
        {
            try
            {
                await RunAsync(action).ConfigureAwait(false);
            }
            catch (StepFailedException failure)
            {
                (failures ??= []).Add(failure);
            }
        }

        if (failures is not null)
        {
            throw new CompensationFailedException(failures, cause);
        }
    }

    public void Remove(Compensation owner) => _pending.RemoveAll(action => ReferenceEquals(action.Owner, owner));

    // In a run that Varig executes, the name is reserved in the run itself as soon as the workflow adds the undo action,
    // so a later operation with the same name fails at once instead of when the run compensates.
    private bool Reserve(string name) =>
        _context is WorkflowContext runContext ? runContext.TryReserveName(name) : _names.Add(name);

    private Task RunAsync(UndoAction action) =>
        _context is WorkflowContext runContext
            ? runContext.RunUndoActionAsync(action)
            : _context.StepAsync(action.Name, action.Action, action.RetryPolicy);

    private List<UndoAction> TakeNewestFirst(Compensation? owner)
    {
        var taken = new List<UndoAction>();
        for (var index = _pending.Count - 1; index >= 0; index--)
        {
            if (owner is null || ReferenceEquals(_pending[index].Owner, owner))
            {
                taken.Add(_pending[index]);
                _pending.RemoveAt(index);
            }
        }

        return taken;
    }
}
