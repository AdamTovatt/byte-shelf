import { QueryClient } from '@tanstack/react-query';
import { isNotFound } from '../services/apiClient';

/** How many times a failed query is asked again. */
export const QUERY_RETRIES = 1;

/** A query's `retry`: asks again, as for any query, unless the server said it is not there. */
export function unlessNotThere(failures: number, error: Error): boolean {
  return failures < QUERY_RETRIES && !isNotFound(error);
}

export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      gcTime: 5 * 60_000,
      refetchOnWindowFocus: false,
      retry: QUERY_RETRIES,
    },
  },
});
