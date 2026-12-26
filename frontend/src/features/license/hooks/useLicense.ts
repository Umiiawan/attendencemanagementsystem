import { useMutation,useQuery,useQueryClient } from '@tanstack/react-query';
import { api } from '../../../lib/api';

export interface LicenseStatus {
  status: string; daysRemaining: number; isReadOnly: boolean; message: string | null;
  issuedAt?: string | null; validityStart?: string | null; expiresAt?: string | null;
  customerName?: string | null; productName?: string | null; graceDays?: number; warningDays?: number;
  hasSubscription?: boolean; isExpired?: boolean; inGrace?: boolean; isActive?: boolean;
  requiresActivation?: boolean; graceEndsAt?: string | null;
}
export interface VendorContact {
  providerName: string; supportEmail: string | null; supportPhone: string | null;
  whatsApp: string | null; website: string | null; renewalInstructions: string | null;
}
export interface ActivationInfo extends LicenseStatus {
  hardwareId: string; productName: string; requiresActivation: boolean; vendor: VendorContact;
}
export interface LicenseAccessState { isRestricted: boolean; reportingAvailable: boolean; message: string }
export interface LicenseHistory {id:string;hwid:string;issuedAt:string;expiresAt:string;status:string;activatedAt:string;productName?:string|null;validityStart?:string|null;customerName?:string|null}
export function useLicense(enabled = true){return useQuery({queryKey:['license','status'],queryFn:async()=> (await api.get<LicenseStatus>('/license/status')).data,refetchInterval:60_000,enabled})}
export function useLicenseAccess(){return useQuery({queryKey:['license','access-state'],queryFn:async()=> (await api.get<LicenseAccessState>('/license/access-state')).data,refetchInterval:60_000})}
export function usePublicLicense(){return useQuery({queryKey:['license','public'],queryFn:async()=> (await api.get<ActivationInfo>('/public/license')).data,refetchInterval:30_000,retry:1})}
export function useHardwareId(){return useQuery({queryKey:['license','hwid'],queryFn:async()=> (await api.get<{hardwareId:string}>('/license/hwid')).data.hardwareId})}
export function useLicenseHistory(){return useQuery({queryKey:['license','history'],queryFn:async()=> (await api.get<LicenseHistory[]>('/license/history')).data})}
export function useImportLicense(){const qc=useQueryClient();return useMutation({mutationFn:async(file:File)=>{const body=new FormData();body.append('file',file);return (await api.post('/license/import',body,{headers:{'Content-Type':'multipart/form-data'}})).data},onSuccess:()=>qc.invalidateQueries({queryKey:['license']})})}
export function useRenewalRequest(){const qc=useQueryClient();return useMutation({mutationFn:async(body:{customerName:string;notes:string})=>(await api.post<{id:string;status:string;requestedAt:string}>('/license/renewal-request',body)).data,onSuccess:()=>qc.invalidateQueries({queryKey:['license']})})}
export async function downloadRenewalRequest(id:string){const response=await api.get(`/license/renewal-request/${id}/download`,{responseType:'blob'});const url=URL.createObjectURL(response.data as Blob);const link=document.createElement('a');link.href=url;link.download=`renewal-request-${id}.json`;document.body.append(link);link.click();link.remove();window.setTimeout(()=>URL.revokeObjectURL(url),1000);}
