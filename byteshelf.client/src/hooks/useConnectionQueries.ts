import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { queryKeys } from '../lib/queryKeys';
import { endConnection, fetchConnectedApps, fetchConnectionRequest } from '../services/connectionService';

/** The signed-in user's connected apps. */
export function useConnectedApps() {
  return useQuery({ queryKey: queryKeys.connections.list, queryFn: fetchConnectedApps });
}

/** An app's request to connect, for the consent page. Not retried: a request that has run out or was answered stays so. */
export function useConnectionRequest(requestId: string) {
  return useQuery({
    queryKey: queryKeys.connections.request(requestId),
    queryFn: () => fetchConnectionRequest(requestId),
    retry: false,
    staleTime: Infinity,
  });
}

export function useEndConnection() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (connectionId: string) => endConnection(connectionId),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: queryKeys.connections.list });
    },
  });
}
