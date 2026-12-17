import { useState, type FormEvent } from 'react';
import toast from 'react-hot-toast';
import { Button, ButtonGroup, Icon, PageLayout, iconMap, useTheme } from '../ui';
import { ConnectedAppsSection } from '../components/ConnectedAppsSection';
import { PasskeysSection } from '../components/PasskeysSection';
import { PasswordInput } from '../components/PasswordInput';
import { PluginsSection } from '../components/PluginsSection';
import { SectionTitle } from '../components/SectionTitle';
import { useChangeOwnPassword, useIsAdmin } from '../hooks/useUserQueries';
import { useSubmit } from '../hooks/useSubmit';
import { validateNewPassword } from '../lib/passwordValidation';

/** The signed-in user's own settings: the theme, their password, their passkeys and their connected apps, and for an admin the server's plugins. Signing out is in the account menu. */
export function SettingsPage() {
  const { theme, setTheme } = useTheme();
  const isAdmin = useIsAdmin();

  return (
    <PageLayout className="space-y-10">
      <h1 className="text-heading-md text-fg">Settings</h1>

      <section className="flex flex-wrap items-center justify-between gap-3">
        <SectionTitle>Theme</SectionTitle>
        <ButtonGroup
          options={[
            { value: 'system', icon: <Icon icon={iconMap.themeSystem} size={18} />, tooltip: 'System' },
            { value: 'light', icon: <Icon icon={iconMap.themeLight} size={18} />, tooltip: 'Light' },
            { value: 'dark', icon: <Icon icon={iconMap.themeDark} size={18} />, tooltip: 'Dark' },
          ]}
          value={theme}
          onChange={setTheme}
          ariaLabel="Theme"
        />
      </section>

      <ChangePasswordSection />
      <PasskeysSection />
      <ConnectedAppsSection />
      {isAdmin && <PluginsSection />}
    </PageLayout>
  );
}

function ChangePasswordSection() {
  const changePassword = useChangeOwnPassword();
  const [currentPassword, setCurrentPassword] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const { error, setError, submit } = useSubmit('Could not update the password');

  const handleSubmit = async (e: FormEvent<HTMLFormElement>): Promise<void> => {
    e.preventDefault();

    const validationError = validateNewPassword(newPassword, confirmPassword);
    if (validationError) {
      setError(validationError);
      return;
    }

    await submit(() => changePassword.mutateAsync({ currentPassword, newPassword }), () => {
      toast.success('Password updated');
      setCurrentPassword('');
      setNewPassword('');
      setConfirmPassword('');
    });
  };

  return (
    <section className="space-y-4">
      <SectionTitle>Change password</SectionTitle>
      <form onSubmit={(event) => void handleSubmit(event)} className="space-y-4">
        <PasswordInput
          label="Current password"
          value={currentPassword}
          onChange={(e) => setCurrentPassword(e.target.value)}
          disabled={changePassword.isPending}
          required
          autoComplete="current-password"
        />
        <PasswordInput
          label="New password"
          value={newPassword}
          onChange={(e) => setNewPassword(e.target.value)}
          disabled={changePassword.isPending}
          required
          autoComplete="new-password"
        />
        <PasswordInput
          label="Confirm the new password"
          value={confirmPassword}
          onChange={(e) => setConfirmPassword(e.target.value)}
          disabled={changePassword.isPending}
          required
          autoComplete="new-password"
          error={error}
        />
        <Button type="submit" variant="main" loading={changePassword.isPending}>
          Update password
        </Button>
      </form>
    </section>
  );
}
