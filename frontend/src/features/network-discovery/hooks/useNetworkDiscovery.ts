import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { api } from '../../../lib/api';
import type { NetworkInterfaceInfo, DiscoveryScanStatus, NetworkCandidate, DiagnosisResult, DiagnosisRequest } from '../types';

export function useNetworkInterfaces() {
  return useQuery({
    queryKey: ['network-interfaces'],
    queryFn: async (): Promise<NetworkInterfaceInfo[]> => {
      const { data } = await api.get('/devices/network/interfaces');
      return data;
    },
    refetchInterval: 10_000,
  });
}

export function useScanStatus() {
  return useQuery({
    queryKey: ['discovery-status'],
    queryFn: async (): Promise<DiscoveryScanStatus> => {
      const { data } = await api.get('/devices/discovery/status');
      return data;
    },
    refetchInterval: (query) => {
      const status = query.state.data;
      return status?.state === 'Scanning' ? 1500 : false;
    },
  });
}

export function useScanResults() {
  const status = useScanStatus();
  return useQuery({
    queryKey: ['discovery-results'],
    queryFn: async (): Promise<NetworkCandidate[]> => {
      const { data } = await api.get('/devices/discovery/results');
      return data;
    },
    enabled: status.data?.state !== 'Scanning',
    refetchInterval: status.data?.state === 'Completed' ? 5000 : false,
  });
}

export function useStartScan() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (interfaceIds: string[]) => {
      await api.post('/devices/discovery/scan', { InterfaceIds: interfaceIds });
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['discovery-status'] });
      queryClient.invalidateQueries({ queryKey: ['discovery-results'] });
    },
  });
}

export function useCancelScan() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async () => {
      await api.post('/devices/discovery/cancel');
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['discovery-status'] });
    },
  });
}

export function useDiagnose() {
  return useMutation({
    mutationFn: async (request: DiagnosisRequest): Promise<DiagnosisResult> => {
      const { data } = await api.post('/devices/network/diagnose', {
        InterfaceId: request.interfaceId,
        ConnectionType: request.connectionType,
        DeviceAddress: request.deviceAddress || null,
        DevicePrefixLength: request.devicePrefixLength,
      });
      return data;
    },
  });
}
