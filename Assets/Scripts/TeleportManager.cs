using UnityEngine;
using UnityEngine.UI;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Collections.Generic;

public class TeleportManager : MonoBehaviour
{
    [Header("Aircraft")]
    public Transform aircraftTransform;
    public Rigidbody aircraftRigidbody;
    public Camera mainCamera;

    [Header("Teleport Settings")]
    public float smoothSeconds = 0.5f;
    public float minAltitude = 0f;
    public float maxAltitude = 20000f;

    [Header("CSV (optional)")]
    // If you want to include the CSV in Resources, place a text asset at Assets/Resources/airports_sample.csv (no extension in Resources.Load)
    public string csvPath = "Assets/Data/airports_sample.csv";
    public TextAsset airportsTextAsset; // optional: assign a TextAsset from Resources or Inspector

    [Header("UI Elements")]
    public InputField latInput;
    public InputField lonInput;
    public InputField altInput;
    public Button teleportLatLonButton;

    public InputField icaoInput;
    public Button teleportIcaoButton;
    public Dropdown icaoDropdown;

    public InputField poiLatInput;
    public InputField poiLonInput;
    public InputField poiAltInput;
    public Button teleportPoiButton;

    public Text statusText;

    // Simple airport record
    public class Airport { public string ICAO; public string Name; public double Lat; public double Lon; }
    Dictionary<string, Airport> airports = new Dictionary<string, Airport>();

    void Start()
    {
        // Load airports from file or TextAsset
        if (airportsTextAsset != null)
        {
            LoadAirportsFromText(airportsTextAsset.text);
        }
        else
        {
            if (File.Exists(csvPath))
                LoadAirportsFromCsv(csvPath);
            else
                Debug.LogWarning("Airport CSV not found at path and no TextAsset assigned.");
        }

        // Wire UI callbacks (safe if fields are null)
        if (teleportLatLonButton != null) teleportLatLonButton.onClick.AddListener(OnTeleportLatLonClicked);
        if (teleportIcaoButton != null) teleportIcaoButton.onClick.AddListener(OnTeleportIcaoClicked);
        if (teleportPoiButton != null) teleportPoiButton.onClick.AddListener(OnTeleportPoiClicked);
        if (icaoDropdown != null) PopulateIcaoDropdown();
    }

    void LoadAirportsFromText(string text)
    {
        airports.Clear();
        using (StringReader sr = new StringReader(text))
        {
            string line;
            while ((line = sr.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                var parts = line.Split(',');
                if (parts.Length < 4) continue;
                if (!double.TryParse(parts[2], NumberStyles.Any, CultureInfo.InvariantCulture, out double lat)) continue;
                if (!double.TryParse(parts[3], NumberStyles.Any, CultureInfo.InvariantCulture, out double lon)) continue;
                var a = new Airport { ICAO = parts[0].Trim(), Name = parts[1].Trim(), Lat = lat, Lon = lon };
                airports[a.ICAO.ToUpper()] = a;
            }
        }
        Debug.Log($"Loaded {airports.Count} airports from text.");
    }

    void LoadAirportsFromCsv(string path)
    {
        if (!File.Exists(path)) { Debug.LogWarning("CSV path not found: " + path); return; }
        LoadAirportsFromText(File.ReadAllText(path));
    }

    void PopulateIcaoDropdown()
    {
        icaoDropdown.ClearOptions();
        var list = new List<string>();
        foreach (var kv in airports)
        {
            list.Add(kv.Key + " - " + kv.Value.Name);
        }
        list.Sort();
        icaoDropdown.AddOptions(list);
        icaoDropdown.onValueChanged.AddListener(index =>
        {
            if (index >= 0 && index < list.Count)
            {
                // set ICAO input to selected ICAO code
                var code = list[index].Split(' ')[0];
                if (icaoInput != null) icaoInput.text = code;
            }
        });
    }

    // UI callbacks
    void OnTeleportLatLonClicked()
    {
        if (!double.TryParse(latInput.text, NumberStyles.Any, CultureInfo.InvariantCulture, out double lat) ||
            !double.TryParse(lonInput.text, NumberStyles.Any, CultureInfo.InvariantCulture, out double lon))
        {
            SetStatus("Invalid lat/lon input.");
            return;
        }
        if (!float.TryParse(altInput.text, NumberStyles.Any, CultureInfo.InvariantCulture, out float alt))
        {
            alt = 1000f;
        }
        alt = Mathf.Clamp(alt, minAltitude, maxAltitude);
        TeleportToLatLon(lat, lon, alt);
    }

    void OnTeleportIcaoClicked()
    {
        string icao = icaoInput.text.Trim().ToUpper();
        if (string.IsNullOrEmpty(icao)) { SetStatus("Enter ICAO code."); return; }
        TeleportToAirport(icao, 10f);
    }

    void OnTeleportPoiClicked()
    {
        if (!double.TryParse(poiLatInput.text, NumberStyles.Any, CultureInfo.InvariantCulture, out double lat) ||
            !double.TryParse(poiLonInput.text, NumberStyles.Any, CultureInfo.InvariantCulture, out double lon))
        {
            SetStatus("Invalid POI lat/lon.");
            return;
        }
        if (!float.TryParse(poiAltInput.text, NumberStyles.Any, CultureInfo.InvariantCulture, out float alt))
            alt = 200f;
        alt = Mathf.Clamp(alt, minAltitude, maxAltitude);
        TeleportToPOI(lat, lon, alt);
    }

    public void TeleportToLatLon(double lat, double lon, float altitude = 1000f)
    {
        Vector3 worldPos = LatLonToUnity(lat, lon, altitude);
        StartCoroutine(SmoothTeleport(worldPos));
        SetStatus($"Teleporting to {lat:F5}, {lon:F5} @ {altitude}m");
    }

    public void TeleportToAirport(string icao, float runwayAltitude = 10f)
    {
        icao = icao.ToUpper();
        if (!airports.ContainsKey(icao)) { SetStatus("ICAO not found: " + icao); Debug.LogWarning("ICAO not found"); return; }
        var a = airports[icao];
        Vector3 pos = LatLonToUnity(a.Lat, a.Lon, runwayAltitude);
        StartCoroutine(SmoothTeleport(pos));
        SetStatus($"Teleporting to {icao} - {a.Name}");
    }

    public void TeleportToPOI(double lat, double lon, float altitude = 200f)
    {
        TeleportToLatLon(lat, lon, altitude);
    }

    IEnumerator SmoothTeleport(Vector3 target)
    {
        if (aircraftTransform == null || aircraftRigidbody == null)
        {
            Debug.LogError("Aircraft references not assigned.");
            SetStatus("Aircraft not assigned in Inspector.");
            yield break;
        }

        // optional: check for collisions at target (simple raycast down)
        RaycastHit hit;
        if (Physics.Raycast(new Vector3(target.x, target.y + 1000f, target.z), Vector3.down, out hit, 2000f))
        {
            // place slightly above hit point to avoid embedding
            target.y = Mathf.Max(target.y, hit.point.y + 2f);
        }

        aircraftRigidbody.isKinematic = true;
        Vector3 start = aircraftTransform.position;
        float t = 0f;
        while (t < smoothSeconds)
        {
            t += Time.deltaTime;
            aircraftTransform.position = Vector3.Lerp(start, target, t / smoothSeconds);
            yield return null;
        }
        aircraftTransform.position = target;
        aircraftRigidbody.velocity = Vector3.zero;
        aircraftRigidbody.angularVelocity = Vector3.zero;
        aircraftTransform.rotation = Quaternion.Euler(0f, aircraftTransform.rotation.eulerAngles.y, 0f);
        aircraftRigidbody.isKinematic = false;
        SetStatus("Teleport complete");
        Debug.Log("Teleport complete");
    }

    Vector3 LatLonToUnity(double lat, double lon, float alt)
    {
        // Simple equirectangular projection around origin; replace with your world mapping
        float scale = 111000f; // meters per degree approx
        float x = (float)(lon * scale);
        float z = (float)(lat * scale);
        return new Vector3(x, alt, z);
    }

    void SetStatus(string text)
    {
        if (statusText != null) statusText.text = text;
        Debug.Log(text);
    }
}
