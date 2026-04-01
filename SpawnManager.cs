using UnityEngine;
using System.Collections.Generic;
using Mirror;

public class SpawnManager : NetworkBehaviour {
    public Transform[] spawnPoints; // Drag your 3D spawn markers here
    
    public Transform GetBestSpawnPoint() {
        Transform bestPoint = spawnPoints[0];
        float maxDistance = 0;

        foreach (Transform pt in spawnPoints) {
            float minDistanceToEnemy = float.MaxValue;
            
            // Check distance to every player currently in the game
            foreach (GameObject player in GameObject.FindGameObjectsWithTag("Player")) {
                float dist = Vector3.Distance(pt.position, player.transform.position);
                if (dist < minDistanceToEnemy) minDistanceToEnemy = dist;
            }

            // We want the point that is "most far" from the nearest enemy
            if (minDistanceToEnemy > maxDistance) {
                maxDistance = minDistanceToEnemy;
                bestPoint = pt;
            }
        }
        return bestPoint;
    }
}