using Parley.Core;

namespace Parley.Desktop.Infrastructure;

internal interface IPreparedProcessStart
{
    IRunningProcess Start(CancellationToken cancellationToken);
}
