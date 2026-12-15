namespace Course26.ApplicationCore;

public interface IChatApplication
{
    Task<Response> Invoke(
        string route,
        Request request,
        string authorization,
        string ip,
        CancellationToken cancellation
    );
}
