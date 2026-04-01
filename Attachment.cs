using UnityEngine;

[CreateAssetMenu(fileName = "NewAttachment", menuName = "Gunsmith/Attachment")]
public class Attachment : ScriptableObject {
    public string attachmentName;
    public GameObject modelPrefab; // The 3D model of the scope/barrel
    
    [Header("Stat Modifiers")]
    public float aimSpeedMod;      // e.g., -0.1f for a heavy scope
    public float recoilMod;        // e.g., -0.2f for a grip
    public float rangeMod;         // e.g., +10f for a long barrel
    public float zoomFOV = 40f;    // The FOV when aiming through this scope
}