import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../../lib/api';
import type { EmployeeOverride, Page, EmployeeSyncStatus } from '../../../lib/types';
import type { AccessLevelDto, CredentialDto, EmployeeDto } from '../types';

export interface EmployeeInput {
  empCode?: string; fullName: string; accessLevelId: string | null; departmentId: string | null;
  shiftId: string | null; punchPolicyId: string | null;
}

export function useEmployees(page: number, search: string, status: string, department = "", sort = "name") {
  const queryClient = useQueryClient();
  const query = useQuery({
    queryKey: ['employees', page, search, status, department, sort],
    queryFn: async () => (await api.get<Page<EmployeeDto>>('/employees', { params: { page, pageSize: 15, search: search || undefined, status: status || undefined, dept: department || undefined, sort } })).data
  });
  const create = useMutation({
    mutationFn: async (input: EmployeeInput) => (await api.post<EmployeeDto>('/employees', input)).data,
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['employees'] })
  });
  const update = useMutation({
    mutationFn: async ({ id, input }: { id: string; input: EmployeeInput }) => (await api.put<EmployeeDto>(`/employees/${id}`, input)).data,
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['employees'] })
  });
  const remove = useMutation({
    mutationFn: async (id: string) => api.delete(`/employees/${id}`),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['employees'] })
  });
  return { ...query, create, update, remove };
}

export async function uploadEmployeePhoto(id: string, file: File) {
  const form = new FormData();
  form.append('file', file);
  return (await api.post(`/employees/${id}/photo`, form, { headers: { 'Content-Type': 'multipart/form-data' } })).data;
}

export async function removeEmployeePhoto(id: string) {
  await api.delete(`/employees/${id}/photo`);
}

export function useAccessLevels(enabled = true) {
  return useQuery({ queryKey: ['access-levels', 'options'], enabled, queryFn: async () => (await api.get<AccessLevelDto[]>('/access-levels')).data });
}

export function useEmployeeCredentials(id: string | null) {
  const queryClient = useQueryClient();
  const query = useQuery({
    queryKey: ['employee-credentials', id], enabled: !!id,
    queryFn: async () => (await api.get<CredentialDto[]>(`/employees/${id}/credentials`)).data
  });
  const add = useMutation({
    mutationFn: async (input: { deviceId: string; credentialType: string }) => (await api.post<CredentialDto>(`/employees/${id}/credentials`, input)).data,
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['employee-credentials', id] })
  });
  const remove = useMutation({
    mutationFn: async (credentialId: string) => api.delete(`/employees/${id}/credentials/${credentialId}`),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['employee-credentials', id] })
  });
  const enroll = useMutation({
    mutationFn: async (credentialId: string) => (await api.post(`/employees/${id}/credentials/${credentialId}/enroll`)).data,
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['employee-credentials', id] })
  });
  return { ...query, add, remove, enroll };
}

export function useEmployeeOverrides(id: string | null) {
  const queryClient = useQueryClient();
  const query = useQuery({
    queryKey: ['employee-overrides', id], enabled: !!id,
    queryFn: async () => (await api.get<EmployeeOverride[]>(`/employees/${id}/overrides`)).data
  });
  const create = useMutation({
    mutationFn: async (input: { doorId: string; allowed: boolean; validFrom: string | null; validTo: string | null; reason: string | null }) =>
      api.post(`/employees/${id}/overrides`, input),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['employee-overrides', id] })
  });
  const remove = useMutation({
    mutationFn: async (overrideId: string) => api.delete(`/employees/${id}/overrides/${overrideId}`),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['employee-overrides', id] })
  });
  return { ...query, create, remove };
}

export function useEmployeeSyncStatus(id: string | null) {
  return useQuery({
    queryKey: ['employee-sync', id], enabled: !!id,
    queryFn: async () => (await api.get<EmployeeSyncStatus[]>(`/devices/${'00000000-0000-0000-0000-000000000000'}/employees/sync-status`)).data
  });
}

export function useEmployeePunches(id: string | null, date: string) {
  return useQuery({
    queryKey: ['employee-punches', id, date], enabled: !!id,
    queryFn: async () => (await api.get<Page<{ id: string; punchTime: string; direction: string; verificationType: string; isProcessed: boolean }>>('/attendance/logs', { params: { employeeId: id, date, page: 1, pageSize: 100 } })).data
  });
}
