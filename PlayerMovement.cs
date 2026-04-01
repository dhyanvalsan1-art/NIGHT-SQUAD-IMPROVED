using UnityEngine;
using Mirror; // Using Mirror Networking (Free)

public class PlayerNetworkController : NetworkBehaviour {
    public CharacterController controller;

    void Update() {
        // CRITICAL: Only move if this is YOUR player object
        if (!isLocalPlayer) return; 

        float x = Input.GetAxis("Horizontal");
        float z = Input.GetAxis("Vertical");
        Vector3 move = transform.right * x + transform.forward * z;
        controller.Move(move * 6f * Time.deltaTime);

        if (Input.GetButtonDown("Fire1")) {
            CmdFireWeapon(); // Tell the server we shot
        }
    }

    [Command] // Runs on Server
    void CmdFireWeapon() {
        // Server validates the shot and tells all clients
        RpcSpawnMuzzleFlash();
        // Check for hit...
    }

    [ClientRpc] // Runs on all Players
    void RpcSpawnMuzzleFlash() {
        // Show the effect on everyone's screen
    }
}