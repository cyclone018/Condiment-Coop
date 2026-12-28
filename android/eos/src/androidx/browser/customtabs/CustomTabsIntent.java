package androidx.browser.customtabs;
// Stand-in (Condiment): opens a link in the system browser if ever asked to.
public final class CustomTabsIntent {
    public final android.content.Intent intent = new android.content.Intent(android.content.Intent.ACTION_VIEW);
    public void launchUrl(android.content.Context context, android.net.Uri url) {
        intent.setData(url);
        intent.addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK);
        context.startActivity(intent);
    }
    public static final class Builder {
        public Builder(CustomTabsSession session) { }
        public Builder setShowTitle(boolean show) { return this; }
        public Builder setDefaultColorSchemeParams(CustomTabColorSchemeParams params) { return this; }
        public CustomTabsIntent build() { return new CustomTabsIntent(); }
    }
}
