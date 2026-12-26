import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../../lib/api';

export interface DeviceNotification {
  id: string; deviceId: string | null; deviceName: string | null; category: string; severity: string;
  title: string; message: string; createdAt: string; eventId: string | null;
  acknowledgedAt: string | null; resolvedAt: string | null; isRead: boolean; readAt: string | null;
}

export interface NotificationPage {
  items: DeviceNotification[]; total: number; page: number; pageSize: number; unreadCount: number;
}

export interface NotificationFilters {
  page: number; pageSize: number; severity?: string; deviceId?: string; unreadOnly?: boolean; category?: string;
}

export function useNotifications(filters: NotificationFilters, enabled = true) {
  return useQuery({
    enabled,
    queryKey: ['notifications', filters],
    queryFn: async () => (await api.get<NotificationPage>('/notifications', {
      params: {
        page: filters.page, pageSize: filters.pageSize,
        severity: filters.severity || undefined, deviceId: filters.deviceId || undefined,
        unreadOnly: filters.unreadOnly || undefined, category: filters.category || undefined
      }
    })).data,
    refetchInterval: 20_000
  });
}

export function useUnreadNotificationCount(enabled = true) {
  return useQuery({
    enabled,
    queryKey: ['notifications', 'unread-count'],
    queryFn: async () => (await api.get<{ count: number }>('/notifications/unread-count')).data.count,
    refetchInterval: 20_000
  });
}

export function useMarkNotificationRead() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (id: string) => api.post(`/notifications/${id}/read`),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['notifications'] })
  });
}

export function useMarkAllNotificationsRead() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (filters: { severity?: string; deviceId?: string; category?: string }) =>
      (await api.post<{ marked: number }>('/notifications/read-all', null, { params: {
        severity: filters.severity || undefined, deviceId: filters.deviceId || undefined, category: filters.category || undefined
      } })).data,
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['notifications'] })
  });
}

export function useAcknowledgeNotification() {
  const queryClient = useQueryClient();
  return useMutation({ mutationFn: (id: string) => api.post(`/notifications/${id}/acknowledge`),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['notifications'] }) });
}
