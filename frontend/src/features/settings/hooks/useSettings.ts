import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../../lib/api';
import type { Settings } from '../../../lib/types';

export function useSettings() {
  return useQuery({ queryKey: ['settings'], queryFn: async () => (await api.get<Settings>('/settings')).data });
}

export function useSaveSettings() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (input: Settings) => (await api.put<Settings>('/settings', input)).data,
    onSuccess: (data) => queryClient.setQueryData(['settings'], data)
  });
}
