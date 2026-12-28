package androidx.security.crypto;
// Stand-in (Condiment): Epic's SDK keeps its anonymous device credentials here. This stores them in the game's
// private preferences (only the game can read them) instead of encrypting them with a Keystore key.
public final class EncryptedSharedPreferences {
    public enum PrefKeyEncryptionScheme { AES256_SIV }
    public enum PrefValueEncryptionScheme { AES256_GCM }
    public static android.content.SharedPreferences create(String fileName, String masterKeyAlias, android.content.Context context,
            PrefKeyEncryptionScheme keyScheme, PrefValueEncryptionScheme valueScheme) {
        return context.getSharedPreferences(fileName, android.content.Context.MODE_PRIVATE);
    }
}
