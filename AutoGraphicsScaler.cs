using UnityEngine;
using UnityEngine.Rendering;

public class AutoGraphicsScaler : MonoBehaviour {
    void Start() {
        // 1. Detect RAM (The biggest bottleneck for mobile FPS)
        int systemMemory = SystemInfo.systemMemorySize;

        if (systemMemory < 3000) { // Under 3GB RAM (Budget/Older 4G)
            ApplySoldierSettings();
        } else if (systemMemory < 6000) { // 4GB - 6GB (Mid-range)
            ApplyDauphinSettings();
        } else { // 8GB+ (Flagship Gaming Phones)
            ApplyLordSettings();
        }
    }

    void ApplySoldierSettings() {
        QualitySettings.SetQualityLevel(0); // "Fastest"
        Application.targetFrameRate = 30;    // Stable over fast
        QualitySettings.shadowDistance = 20; // Only close shadows
        Debug.Log("PERFORMANCE: Soldier Tier Applied (Max Stability)");
    }

    void ApplyDauphinSettings() {
        QualitySettings.SetQualityLevel(2); // "Simple"
        Application.targetFrameRate = 60;
        QualitySettings.shadowDistance = 50;
        Debug.Log("PERFORMANCE: Dauphin Tier Applied (Balanced)");
    }

    void ApplyLordSettings() {
        QualitySettings.SetQualityLevel(5); // "Ultra"
        Application.targetFrameRate = 120;   // For 120Hz screens
        QualitySettings.shadowDistance = 150;
        Debug.Log("PERFORMANCE: Lord Tier Applied (High Fidelity)");
    }
}