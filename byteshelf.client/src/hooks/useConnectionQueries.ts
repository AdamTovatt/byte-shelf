import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { queryKeys } from '../lib/queryKeys';
import { endConnection, fetchConnectedApps } from '../services/connectionService';

/** The signed-in user's connected apps. */
export function useConnectedApps() {
  return useQuery({ queryKey: queryKeys.connections.list, queryFn: fetchConnectedApps });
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
