using System.Collections;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// In rain or snow, dresses every humanoid in the scene for the weather (WeatherOutfit), including
    /// pedestrians that appear later. Off for any other weather, or with AUTOTRIAL_NO_OUTFITS=1.
    /// </summary>
    public class WeatherOutfitter : MonoBehaviour
    {
        public string weather;

        public static void Install(string weather)
        {
            if (weather != "rain" && weather != "snow") { return; }
            if (System.Environment.GetEnvironmentVariable("AUTOTRIAL_NO_OUTFITS") == "1") { return; }
            if (FindObjectOfType<WeatherOutfitter>() != null) { return; }
            new GameObject("WeatherOutfitter").AddComponent<WeatherOutfitter>().weather = weather;
        }

        private IEnumerator Start()
        {
            while (true)
            {
                foreach (var a in FindObjectsOfType<Animator>())
                {
                    if (a.avatar == null || !a.avatar.isHuman) { continue; }
                    if (a.GetComponent<WeatherOutfit>() != null) { continue; }
                    a.gameObject.AddComponent<WeatherOutfit>().weather = weather;
                }
                yield return new WaitForSeconds(0.25f);
            }
        }
    }
}
