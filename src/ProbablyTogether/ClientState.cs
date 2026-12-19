namespace ProbablyTogether;

public enum ClientState
{
	Idle,
	Connecting,
	Handshake,
	AwaitSnapshot,
	Loading,
	Ready,
	/// In the host's lobby before the shop starts (Systems.LobbyNet); not in a session yet.
	Lobby
}
