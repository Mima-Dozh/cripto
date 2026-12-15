using System.Text.Json.Nodes;

namespace Course26.ApplicationCore;

public interface IChatStore
{
    List<JsonObject> ActiveRooms();
    List<JsonObject> FindUser(string login);
    void AddUser(string login, string salt, string hash);
    List<JsonObject> RoomsForUser(string user);
    List<JsonObject> ContactsForUser(string user);
    List<JsonObject> FindContact(string a, string b);
    void AddContact(string a, string b, string requester);
    void AcceptContact(string a, string b);
    void RemoveContact(string a, string b);
    List<JsonObject> RoomsBetween(string a, string b);
    void CloseRoom(string room);
    List<JsonObject> AcceptedContact(string a, string b);
    void CreateRoom(string room, string a, string b, string algorithm, string mode, string padding, string dhModulus = "", string dhGenerator = "");
    List<RoomMember> Members(string room);
    void SetMemberKey(string room, string user, string key);
    List<JsonObject> FindRoom(string room);
}
