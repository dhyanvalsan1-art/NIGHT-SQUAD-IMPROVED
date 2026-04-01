using UnityEngine;

public class WeaponGunsmith : MonoBehaviour {
    public Transform scopeMountPoint; // A small empty GameObject on the gun rail
    private GameObject currentScopeModel;

    public void ApplyAttachment(Attachment newAttachment) {
        // 1. Remove old 3D model if it exists
        if (currentScopeModel != null) Destroy(currentScopeModel);

        // 2. Spawn and attach the new 3D model
        currentScopeModel = Instantiate(newAttachment.modelPrefab, scopeMountPoint);
        currentScopeModel.transform.localPosition = Vector3.zero;

        // 3. Update the Weapon Stats
        WeaponSystem ws = GetComponent<WeaponSystem>();
        ws.recoilAmount += newAttachment.recoilMod;
        ws.adsSpeed += newAttachment.aimSpeedMod;
        ws.zoomFOV = newAttachment.zoomFOV;

        Debug.Log("Gunsmith: " + newAttachment.attachmentName + " equipped.");
    }
}