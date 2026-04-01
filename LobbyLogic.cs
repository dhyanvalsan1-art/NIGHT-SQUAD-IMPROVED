using UnityEngine;
using System.Collections.Generic;

public class LobbyLogic : MonoBehaviour {
    public long playerTotalKills;

    public string GetMatchTier() {
        if (playerTotalKills > 500000) return "Lord_Tier";
        if (playerTotalKills > 5000) return "Dauphin_Tier";
        return "Soldier_Tier";
    }

    // When searching for a match:
    public void FindMatch() {
        string tier = GetMatchTier();
        Debug.Log("Searching for matches in: " + tier);
        // Connect to a Mirror/Relay room tagged with this tier name
    }
}