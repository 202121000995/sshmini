namespace SSHMini.Core.Models;

public enum ScpTransferState
{
    Waiting,
    Transferring,
    Completed,
    Canceled,
    Failed
}
