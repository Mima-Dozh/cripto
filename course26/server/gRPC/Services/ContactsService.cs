using Grpc.Core;

namespace Course26.Server;

public sealed class ContactsService(ChatEndpoint endpoint) : Contacts.ContactsBase
{
    public override Task<ContactRequestResponse> ContactRequest(ContactRequestRequest request, ServerCallContext context) =>
        endpoint.Call<ContactRequestResponse>("ContactRequest", request, context);

    public override Task<ContactAnswerResponse> ContactAnswer(ContactAnswerRequest request, ServerCallContext context) =>
        endpoint.Call<ContactAnswerResponse>("ContactAnswer", request, context);

    public override Task<ContactRemoveResponse> ContactRemove(ContactRemoveRequest request, ServerCallContext context) =>
        endpoint.Call<ContactRemoveResponse>("ContactRemove", request, context);
}
