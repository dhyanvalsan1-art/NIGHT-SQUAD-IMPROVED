using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;

public class MainMenuManager : MonoBehaviour {
    [Header("UI Panels")]
    public GameObject mainPanel;
    public GameObject gunsmithPanel;
    public GameObject storePanel;

    [Header("3D Camera Positions")]
    public Transform cameraTransform;
    public Transform posMain, posGunsmith, posStore;

    [Header("Currency Display")]
    public TextMeshProUGUI currencyText;
    public GameStore gameStore; // Reference to our XOR secured store

    void Start() {
        ShowMain();
        UpdateUI();
    }

    public void UpdateUI() {
        // Display that 12,000,000 goal!
        currencyText.text = "CASH: $" + gameStore.GetCurrency().ToString("N0");
    }

    // Navigation Logic
    public void ShowGunsmith() => MoveCamera(posGunsmith, gunsmithPanel);
    public void ShowStore() => MoveCamera(posStore, storePanel);
    public void ShowMain() => MoveCamera(posMain, mainPanel);

    private void MoveCamera(Transform target, GameObject panelToShow) {
        // Close all panels
        mainPanel.SetActive(false);
        gunsmithPanel.SetActive(false);
        storePanel.SetActive(false);

        // Move the camera to the 3D station (Gunsmith table, Store shelf, etc.)
        StopAllCoroutines();
        StartCoroutine(SmoothMove(target));
        
        panelToShow.SetActive(true);
    }

    System.Collections.IEnumerator SmoothMove(Transform target) {
        float t = 0;
        while (t < 1) {
            t += Time.deltaTime * 5f; // Speed of camera transition
            cameraTransform.position = Vector3.Lerp(cameraTransform.position, target.position, t);
            cameraTransform.rotation = Quaternion.Lerp(cameraTransform.rotation, target.rotation, t);
            yield return null;
        }
    }

    public void StartMatch() {
        SceneManager.LoadScene("Map_Soldier_Training"); // Load your first map
    }
}
public void BuyLordSkin(int cost) {
    if (gameStore.GetCurrency() >= cost) {
        gameStore.SpendCurrency(cost);
        UpdateUI();
        Debug.Log("LORD SKIN UNLOCKED.");
        // Play the 'Computer Guy' radio confirm sound here!
    } else {
        Debug.Log("INSUFFICIENT FUNDS. KEEP GRINDING, SOLDIER.");
    }
}