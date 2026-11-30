import { createContext, useContext, useEffect, useState, useSyncExternalStore } from 'react';
import { pluginHost, type ListedPlugin, type PluginHostState } from '../lib/plugins/pluginHost';
import { usePlugins } from './usePlugins';

/** What the plugins loaded so far add, and which failed. */
export function usePluginHost(): PluginHostState {
  return useSyncExternalStore(pluginHost.subscribe, pluginHost.state);
}

/** The plugins there are, as a list from the server tells them: none known while it loads, or when it failed. */
export interface PluginList {
  plugins: readonly ListedPlugin[] | undefined;
  isError: boolean;
}

/**
 * The list of plugins what is under it loads, for a page that reads another than the signed-in user's, as a
 * share link's page reads the link's own; the signed-in user's when null, as everywhere else.
 */
export const PluginListOf = createContext<PluginList | null>(null);

/** The plugins there are, as the list in use tells them. */
function useListedPlugins(enabled = true): PluginList {
  const provided = useContext(PluginListOf);
  const signedIn = usePlugins(enabled && provided === null);
  return provided ?? { plugins: signedIn.data?.plugins, isError: signedIn.isError };
}

/** Loads the plugins' parts in the web UI, once the server has told which there are, by the list in use. */
export function useLoadPlugins(enabled: boolean): void {
  const { plugins } = useListedPlugins(enabled);

  useEffect(() => {
    if (plugins) void pluginHost.load(plugins);
  }, [plugins]);
}

/** Whether each plugin has been loaded or has failed, or which there are cannot be told. */
export function usePluginsSettled(): boolean {
  const { plugins: listed, isError } = useListedPlugins();
  const { plugins, failures } = usePluginHost();

  // By what the server lists, not by what is under way: loading starts only after the list is here.
  if (!listed) return isError;
  return listed.every(({ id, moduleUrl }) => !moduleUrl || failures.has(id) || plugins.some((plugin) => plugin.id === id));
}

/** How long something waits for plugins still loading. */
const PATIENCE_MS = 3_000;

/** Whether to wait for plugins that are still loading: until they are, at most `PATIENCE_MS`. */
export function usePluginsAwaited(): boolean {
  const settled = usePluginsSettled();
  const [isOver, setIsOver] = useState(settled);
  // For good: a plugin added later, as after a restart of the server, is not waited for.
  if (settled && !isOver) setIsOver(true);

  useEffect(() => {
    if (isOver) return undefined;
    const over = setTimeout(() => setIsOver(true), PATIENCE_MS);
    return () => clearTimeout(over);
  }, [isOver]);

  return !settled && !isOver;
}
