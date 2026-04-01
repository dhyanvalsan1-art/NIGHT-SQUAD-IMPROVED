using UnityEngine;

public class SeasonManager : MonoBehaviour {
    public int currentSeasonXP;
    public int xpPerTier = 1000;
    
    // XOR key for security
    private int cryptoKey = 55432;
    private int encryptedXP;

    public void AddXP(int amount) {
        int current = GetXP();
        encryptedXP = (current + amount) ^ cryptoKey;
        CheckTierUnlock();
    }

    public int GetXP() => encryptedXP ^ cryptoKey;

    void CheckTierUnlock() {
        int currentTier = GetXP() / xpPerTier;
        Debug.Log("Current Season Tier: " + currentTier);
        // Logic: If currentTier == 50, unlock a 'The Lord' exclusive skin
    }
}