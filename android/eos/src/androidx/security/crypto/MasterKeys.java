package androidx.security.crypto;
// Stand-in (Condiment): no Keystore key; see EncryptedSharedPreferences.
public final class MasterKeys {
    public static final android.security.keystore.KeyGenParameterSpec AES256_GCM_SPEC = null;
    public static String getOrCreate(android.security.keystore.KeyGenParameterSpec spec) { return "condiment"; }
}
