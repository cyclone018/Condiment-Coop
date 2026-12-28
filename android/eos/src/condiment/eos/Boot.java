package condiment.eos;

// Starts Epic's SDK for the Quest co-op port. The mod adds this dex (with Epic's classes) to the game's class loader;
// the native library, loaded from here, finds its classes through that loader.
public final class Boot {
    public static String start(android.app.Activity activity, String library) {
        try {
            System.load(library);
            com.epicgames.mobile.eossdk.EOSSDK.init(activity);
            return "";
        } catch (Throwable error) {
            return error.toString();
        }
    }
}
