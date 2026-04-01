using UnityEngine;

public class LordExchangeSystem : MonoBehaviour 
{
    private int cryptoKey = 77231; // Unique key for the Lord's currency
    private int encryptedCoupons;
    private bool hasReceivedFreeGift = false;

    // Call this during the 'The Dauphin' (MVP 2) startup
    public void GrantLordlyWelcome() 
    {
        if (!hasReceivedFreeGift) 
        {
            AddCoupons(100);
            hasReceivedFreeGift = true;
            Debug.Log("The Lord has granted you 100 Starter Coupons.");
        }
    }

    public int GetCoupons() => encryptedCoupons ^ cryptoKey;

    public void AddCoupons(int amount) 
    {
        int current = GetCoupons();
        encryptedCoupons = (current + amount) ^ cryptoKey;
    }

    // Exchange logic for the 'The Soldier' to become 'The Dauphin'
    public bool ExchangeCoupons(int cost, string weaponName) 
    {
        if (GetCoupons() >= cost) 
        {
            AddCoupons(-cost);
            UnlockWeapon(weaponName);
            return true;
        }
        return false;
    }

    private void UnlockWeapon(string weapon) 
    {
        Debug.Log($"Royal Armory: {weapon} has been added to your loadout.");
        // SYNC: Push the unlocked status to Firebase here
    }
}