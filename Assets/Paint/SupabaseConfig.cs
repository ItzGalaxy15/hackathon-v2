using UnityEngine;

// Create via: right-click Assets/Paint -> Create -> Paint -> Supabase Config.
// Fill in the project URL and the PUBLIC (anon / publishable) key only.
// Never put the secret or service_role key here: anything in the build can be read.
[CreateAssetMenu(fileName = "SupabaseConfig", menuName = "Paint/Supabase Config")]
public class SupabaseConfig : ScriptableObject
{
    [Tooltip("Project URL, e.g. https://xxxx.supabase.co")]
    public string url;

    [Tooltip("Public anon / publishable key. Not the secret key.")]
    public string anonKey;

    public bool IsSet => !string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(anonKey);

    // REST endpoint for tables, e.g. https://xxxx.supabase.co/rest/v1/
    public string RestUrl => url.TrimEnd('/') + "/rest/v1/";

    void OnValidate()
    {
        if (!string.IsNullOrEmpty(anonKey) && anonKey.StartsWith("sb_secret_"))
            Debug.LogError("SupabaseConfig: this is a SECRET key. Replace it with the public anon/publishable key.", this);
    }
}
