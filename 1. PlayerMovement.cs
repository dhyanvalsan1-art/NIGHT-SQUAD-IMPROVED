using UnityEngine;

public class PlayerMovement : MonoBehaviour {
    public float walkSpeed = 6f, sprintSpeed = 10f, slideForce = 15f;
    public float tiltAmount = 2.0f, smooth = 5.0f;
    public bool isSliding, isProne;
    private CharacterController controller;
    private Vector3 moveDirection;

    void Start() => controller = GetComponent<CharacterController>();

    void Update() {
        float x = Input.GetAxis("Horizontal");
        float z = Input.GetAxis("Vertical");

        // Movement & Sprinting
        float speed = Input.GetKey(KeyCode.LeftShift) ? sprintSpeed : walkSpeed;
        moveDirection = (transform.right * x + transform.forward * z) * speed;
        controller.Move(moveDirection * Time.deltaTime);

        // Slide Logic
        if (Input.GetKeyDown(KeyCode.C) && speed > walkSpeed) StartSlide();
        
        // Procedural Juice (Tilt & FOV)
        float tilt = -x * tiltAmount;
        float targetFOV = Input.GetKey(KeyCode.LeftShift) ? 75f : 60f;
        Camera.main.fieldOfView = Mathf.Lerp(Camera.main.fieldOfView, targetFOV, Time.deltaTime * 2f);
        Quaternion targetRot = Quaternion.Euler(0, 0, tilt);
        Camera.main.transform.localRotation = Quaternion.Slerp(Camera.main.transform.localRotation, targetRot, Time.deltaTime * smooth);
    }

    void StartSlide() {
        isSliding = true;
        controller.height = 1.0f; // Lower hitbox
        Invoke("EndSlide", 1.0f);
    }
    void EndSlide() { isSliding = false; controller.height = 2.0f; }
}