using UnityEngine;

public class MiniMapController : MonoBehaviour {
    public Transform player;

    void LateUpdate() {
        // Keep the camera strictly above the player
        Vector3 newPosition = player.position;
        newPosition.y = transform.position.y;
        transform.position = newPosition;

        // Ensure the map rotates with the player for easy navigation
        transform.rotation = Quaternion.Euler(90f, player.eulerAngles.y, 0f);
    }
}