using UnityEngine;
using System.Collections.Generic;

public class WeaponSystem : MonoBehaviour {
    public float damage = 25f, range = 100f;
    private Vector3 previousFramePos;

    void Update() {
        if (Input.GetButtonDown("Fire1")) Fire();
        previousFramePos = transform.position;
    }

    void Fire() {
        // Sub-tick Accuracy calculation
        float lerpFactor = (Time.time - Time.fixedTime) / Time.fixedDeltaTime;
        Vector3 preciseOrigin = Vector3.Lerp(previousFramePos, transform.position, lerpFactor);

        if (Physics.Raycast(preciseOrigin, transform.forward, out RaycastHit hit, range)) {
            if (hit.transform.CompareTag("Enemy")) {
                // Trigger global kill event via GameManager
                GameManager.Instance.ProcessKill(hit.transform.name, hit.distance);
            }
        }
    }
}
// Inside your Shooting/Hit Logic:
GameManager.Instance.ProcessKill(this.gameObject, hitObject);
