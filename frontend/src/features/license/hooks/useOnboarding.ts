import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../../lib/api';
import type { AuthUser } from '../../../lib/auth';

export interface OnboardingInfo {
  status: string; daysRemaining: number; isReadOnly: boolean;
  expiresAt: string | null; graceEndsAt: string | null;
  requiresActivation: boolean; inGrace: boolean; subscriptionActive: boolean;
  adminExists: boolean; setupCompleted: boolean; ownerCredentialConfigured: boolean; signupAllowed: boolean;
  hardwareId: string; productName: string; companyName: string; warningDays: number; graceDays: number;
  message: string;
  vendor: { providerName: string; supportEmail: string | null; supportPhone: string | null; whatsApp: string | null; website: string | null; renewalInstructions: string | null };
}

export interface LoginResult { token: string; expiresAt: string; user: AuthUser; license?: { status: string; daysRemaining: number; isReadOnly: boolean; isExpired: boolean; inGrace: boolean; requiresActivation: boolean; expiresAt: string | null; warningDays: number; graceDays: number; message: string | null } | null }

export function useOnboarding() {
  return useQuery({ queryKey: ['onboarding'], queryFn: async () => (await api.get<OnboardingInfo>('/public/onboarding')).data, retry: 1 });
}

export function useActivateSubscription() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (input: { credential: string; requestId: string }) =>
      (await api.post<OnboardingInfo>('/public/onboarding/activate', input)).data,
    onSuccess: () => qc.invalidateQueries({ queryKey: ['onboarding'] })
  });
}

export function useCreateInitialAdministrator() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (input: { fullName: string; username: string; password: string }) =>
      (await api.post<LoginResult>('/public/onboarding/administrator', input)).data,
    onSuccess: () => qc.invalidateQueries({ queryKey: ['onboarding'] })
  });
}

export function useRenewSubscription() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (input: { credential: string; requestId: string }) =>
      (await api.post<{ status: string; expiresAt: string | null; daysRemaining: number; message: string | null }>('/license/renew', input)).data,
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['license'] });
      void qc.invalidateQueries({ queryKey: ['onboarding'] });
    }
  });
}
