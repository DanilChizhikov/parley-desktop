using Parley.Core;

namespace Parley.Desktop.Infrastructure;

internal interface ISynchronousProcessLauncher
{
    IPreparedProcessStart Prepare(ProcessRequest request);
}
