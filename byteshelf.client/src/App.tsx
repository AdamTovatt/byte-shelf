import { BrowserRouter, Routes, Route, Navigate, Outlet, useLocation } from 'react-router-dom';
import { Toaster } from 'react-hot-toast';
import { AuthProvider, useAuth } from './contexts/AuthContext';
import { DialogHost } from './contexts/DialogHost';
import { UploadHost } from './contexts/UploadHost';
import { LoginPage } from './pages/LoginPage';
import { ForgotPasswordPage } from './pages/ForgotPasswordPage';
import { ResetPasswordPage } from './pages/ResetPasswordPage';
import { ShelvesPage } from './pages/ShelvesPage';
import { ShelfPage } from './pages/ShelfPage';
import { TrashPage } from './pages/TrashPage';
import { ShelfSettingsPage } from './pages/ShelfSettingsPage';
import { UsersPage } from './pages/UsersPage';
import { SettingsPage } from './pages/SettingsPage';
import { ReplicationPage } from './pages/ReplicationPage';
import { SharePage } from './pages/SharePage';
import { ConnectPage } from './pages/ConnectPage';
import { CleanupBoundary } from './components/CleanupBoundary';
import { NewVersionBanner } from './components/NewVersionBanner';
import { StartupToast } from './components/StartupToast';
import { AppShell } from './components/layout/AppShell';
import { useInvalidationStream } from './hooks/useInvalidationStream';
import { useLoadPlugins } from './hooks/usePluginHost';
import { SHELF_ROUTE_PATTERNS } from './lib/shelfPaths';
import { ROUTES, type SignInReturn } from './lib/routes';
import { KnownRole } from './components/KnownRole';

function ProtectedRoute() {
  const { isAuthenticated } = useAuth();

  // The live-update stream lives with the signed-in shell: one connection keeps every cached query
  // fresh across the whole app.
  useInvalidationStream(isAuthenticated);
  useLoadPlugins(isAuthenticated);

  if (!isAuthenticated) {
    return <SignInFirst />;
  }

  return (
    <UploadHost>
      <AppShell>
        {/* As a page is left, so is what plugins draw in it. */}
        <CleanupBoundary>
          <Outlet />
        </CleanupBoundary>
      </AppShell>
    </UploadHost>
  );
}

/** Pages only admins see; anyone else is sent home rather than shown a page the server refuses. */
function AdminRoute() {
  return <KnownRole>{(isAdmin) => (isAdmin ? <Outlet /> : <Navigate to={ROUTES.HOME} replace />)}</KnownRole>;
}

/**
 * The consent page, signed in but outside the app's shell: someone not signed in signs in first and comes back to it,
 * the request to connect still in its address.
 */
function ConnectRoute() {
  const { isAuthenticated } = useAuth();
  return isAuthenticated ? <ConnectPage /> : <SignInFirst />;
}

/** Sends someone not signed in to the sign-in page, and back to the page they asked for once signed in. */
function SignInFirst() {
  const location = useLocation();
  const state: SignInReturn = { returnTo: `${location.pathname}${location.search}` };
  return <Navigate to={ROUTES.LOGIN} replace state={state} />;
}

function AppRoutes() {
  const { isAuthenticated } = useAuth();

  return (
    <Routes>
      <Route path={ROUTES.LOGIN} element={isAuthenticated ? <Navigate to={ROUTES.HOME} replace /> : <LoginPage />} />
      <Route path={ROUTES.FORGOT_PASSWORD} element={<ForgotPasswordPage />} />
      <Route path={ROUTES.RESET_PASSWORD} element={<ResetPasswordPage />} />
      {/* Anyone's who holds the link, signed in or not, and nothing of the signed-in app's around it. */}
      <Route path={ROUTES.SHARE} element={<SharePage />} />
      <Route path={ROUTES.CONNECT} element={<ConnectRoute />} />
      <Route element={<ProtectedRoute />}>
        <Route path={ROUTES.HOME} element={<ShelvesPage />} />
        <Route path={SHELF_ROUTE_PATTERNS.shelf} element={<ShelfPage />} />
        <Route path={SHELF_ROUTE_PATTERNS.files} element={<ShelfPage />} />
        <Route path={SHELF_ROUTE_PATTERNS.trash} element={<TrashPage />} />
        {/* Everyone's: it shows an admin's tabs only to admins. */}
        <Route path={SHELF_ROUTE_PATTERNS.settings} element={<ShelfSettingsPage />} />
        <Route path={ROUTES.SETTINGS} element={<SettingsPage />} />
        <Route element={<AdminRoute />}>
          <Route path={ROUTES.USERS} element={<UsersPage />} />
          <Route path={ROUTES.REPLICATION} element={<ReplicationPage />} />
        </Route>
      </Route>
      <Route path="*" element={<Navigate to={isAuthenticated ? ROUTES.HOME : ROUTES.LOGIN} replace />} />
    </Routes>
  );
}

function App() {
  return (
    <BrowserRouter>
      <AuthProvider>
        <NewVersionBanner />
        <Toaster
          position="bottom-right"
          // A long unbroken run, such as a path in the server's own message, wraps rather than leaving
          // the toast; names the app puts in a toast are cut in the middle (NameLine), which needs the
          // message to be able to shrink to the toast's width. Wider than the library's 350px from sm up,
          // so a name beside an action such as Undo keeps a useful part; a phone keeps 350px.
          toastOptions={{ className: '!bg-panel !text-fg !border !border-border !text-body-md !shadow-brand-lg [overflow-wrap:anywhere] [&>[role=status]]:min-w-0 sm:!max-w-[32rem]' }}
        />
        <StartupToast />
        <DialogHost>
          <AppRoutes />
        </DialogHost>
      </AuthProvider>
    </BrowserRouter>
  );
}

export default App;
