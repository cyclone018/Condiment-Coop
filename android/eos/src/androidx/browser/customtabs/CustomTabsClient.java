package androidx.browser.customtabs;
// Stand-in (Condiment): reports no browser, so Epic's SDK never connects to one.
public class CustomTabsClient {
    public static boolean bindCustomTabsService(android.content.Context context, String packageName, CustomTabsServiceConnection connection) { return false; }
    public boolean warmup(long flags) { return false; }
    public CustomTabsSession newSession(CustomTabsCallback callback) { return null; }
}
