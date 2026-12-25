package thorpdf.motor;

import android.app.Service;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.ContextWrapper;
import android.content.Intent;
import android.content.IntentFilter;
import android.os.IBinder;

/**
 * El motor de THOR en un proceso aislado de Android (isolatedProcess): tiene una identidad propia sin permisos y no puede abrir archivos ni usar
 * la red. Es lo equivalente al AppContainer de Windows. Va en Java porque en un proceso así Android no arranca .NET solo: hay que pedirlo.
 */
public final class EngineService extends Service {
    private IBinder engine;

    @Override
    public IBinder onBind(Intent intent) {
        if (engine == null) {
            mono.MonoPackageManager.LoadApplication(new IsolatedContext(getApplicationContext()));
            engine = new EngineBinder();
        }
        return engine;
    }

    /** Al arrancar, .NET se suscribe a los cambios de zona horaria; un proceso aislado no puede y el motor no lo necesita. */
    private static final class IsolatedContext extends ContextWrapper {
        IsolatedContext(Context base) {
            super(base);
        }

        @Override
        public Intent registerReceiver(BroadcastReceiver receiver, IntentFilter filter) {
            return null;
        }

        @Override
        public Intent registerReceiver(BroadcastReceiver receiver, IntentFilter filter, int flags) {
            return null;
        }
    }
}
