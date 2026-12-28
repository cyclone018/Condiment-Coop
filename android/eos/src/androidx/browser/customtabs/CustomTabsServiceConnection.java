package androidx.browser.customtabs;
// Stand-in (Condiment).
public abstract class CustomTabsServiceConnection implements android.content.ServiceConnection {
    public abstract void onCustomTabsServiceConnected(android.content.ComponentName name, CustomTabsClient client);
    @Override public final void onServiceConnected(android.content.ComponentName name, android.os.IBinder service) { }
}
