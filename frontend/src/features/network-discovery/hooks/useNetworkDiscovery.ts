import { useState } from 'react';
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { api } from '../../../lib/api';
import type { NetworkInterfaceInfo, DiscoveryScanStatus, NetworkCandidate, DiagnosisResult, DiagnosisRequest, DiscoverySettings, DeviceFingerprint, IdentifyRequest, AuthenticationOutcome, AuthenticateRequest } from '../types';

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
      return status?.state === 'Scanning' ? 1500 : 5000;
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
    refetchInterval: status.data?.state === 'Scanning' ? false : 5000,
  });
}

export function useStartScan() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (interfaceIds: string[]) => {
      await api.post('/devices/discovery/scan', { InterfaceIds: interfaceIds });
    },
    onSuccess: () => {
      queryClient.setQueryData(['discovery-results'], []);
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

export function useDiscoverySettings() {
  return useQuery({
    queryKey: ['discovery-settings'],
    queryFn: async (): Promise<DiscoverySettings> => (await api.get('/devices/discovery/settings')).data,
    refetchInterval: 10_000
  });
}

export function useSaveDiscoverySettings() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (settings: Omit<DiscoverySettings, 'updatedAt' | 'lastCompletedScanAt' | 'lastScanState' | 'lastScanResultCount'>) =>
      (await api.put<DiscoverySettings>('/devices/discovery/settings', settings)).data,
    onSuccess: (saved) => { queryClient.setQueryData(['discovery-settings'], saved); }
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

export function useIdentify() {
  return useMutation({
    mutationFn: async (request: IdentifyRequest): Promise<DeviceFingerprint> => {
      const { data } = await api.post('/devices/discovery/identify', {
        Address: request.address,
        InterfaceId: request.interfaceId,
        ObservedOpenPorts: request.observedOpenPorts,
        MacAddress: request.macAddress ?? null,
      });
      return data;
    },
  });
}

export function useAuthenticate() {
  // Credential-bearing requests must not enter the React Query mutation cache.
  const [isPending, setIsPending] = useState(false);
  const mutateAsync = async (request: AuthenticateRequest): Promise<AuthenticationOutcome> => {
    setIsPending(true);
    try {
      const { data } = await api.post('/devices/discovery/authenticate', {
        Address: request.address,
        InterfaceId: request.interfaceId,
        Protocol: request.protocol,
        Port: request.port ?? null,
        Username: request.username ?? null,
        Password: request.password ?? null,
        CommunicationKey: request.communicationKey ?? null,
      });
      return data;
    } finally {
      setIsPending(false);
    }
  };
  return { isPending, mutateAsync };
}
