using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Varig.Analyzers;

// The I/O that VARIG004 reports: a method or a property of a type on the list, of a type that derives from one or
// implements one, and an extension method on one. A list of types instead of namespaces keeps out the types of
// System.IO and System.Net that do no I/O, such as Path, MemoryStream and HttpStatusCode. Creating a client or a
// connection does no I/O, so only new FileStream(...), which opens the file, is reported.
internal sealed class DirectIoApi : IStepOnlyApi
{
    private readonly TypeSet _ioTypes;
    private readonly TypeSet _fileStream;

    private DirectIoApi(TypeSet ioTypes, TypeSet fileStream)
    {
        _ioTypes = ioTypes;
        _fileStream = fileStream;
    }

    public static DirectIoApi? Find(Compilation compilation)
    {
        var ioTypes = TypeSet.Find(
            compilation,
            "System.Net.Http.HttpClient",
            "System.IO.File",
            "System.IO.Directory",
            "System.IO.FileSystemInfo",
            "System.IO.FileStream",
            "Microsoft.EntityFrameworkCore.DbContext",
            "System.Data.IDbConnection",
            "System.Data.IDbCommand",
            "System.Data.Common.DbDataSource",
            "System.Net.Sockets.Socket",
            "System.Net.Sockets.TcpClient",
            "System.Net.Sockets.UdpClient",
            "System.Diagnostics.Process");
        return ioTypes.IsEmpty ? null : new DirectIoApi(ioTypes, TypeSet.Find(compilation, "System.IO.FileStream"));
    }

    public string? FindUse(IOperation operation) => operation switch
    {
        IPropertyReferenceOperation { Property: var property } when _ioTypes.Contains(property.ContainingType) =>
            MemberNames.Of(property),
        IInvocationOperation { TargetMethod: var method } when _ioTypes.Contains(MemberNames.ReceiverType(method)) =>
            MemberNames.Of(method),
        IObjectCreationOperation { Type: { } type } when _fileStream.Contains(type) => MemberNames.OfCreation(type),
        _ => null,
    };
}
