import { useMutation,useQuery,useQueryClient } from '@tanstack/react-query';
import { api } from '../../../lib/api';
import type { DeviceDto,DeviceInput,Page } from '../types';
export function useDevices(page:number,search:string,status:string){const qc=useQueryClient();const query=useQuery({queryKey:['devices',page,search,status],queryFn:async()=> (await api.get<Page<DeviceDto>>('/devices',{params:{page,pageSize:12,search:search||undefined,status:status||undefined}})).data});
 const create=useMutation({mutationFn:async(input:DeviceInput)=>(await api.post<DeviceDto>('/devices',input)).data,onSuccess:()=>qc.invalidateQueries({queryKey:['devices']})});
 const update=useMutation({mutationFn:async({id,input}:{id:string;input:DeviceInput})=>(await api.put<DeviceDto>(`/devices/${id}`,input)).data,onSuccess:()=>qc.invalidateQueries({queryKey:['devices']})});
 const remove=useMutation({mutationFn:async(id:string)=>api.delete(`/devices/${id}`),onSuccess:()=>qc.invalidateQueries({queryKey:['devices']})});
 const operate=useMutation({mutationFn:async({id,action}:{id:string;action:'test-connection'|'sync'})=>(await api.post(`/devices/${id}/${action}`,action==='sync'?{confirm:true,reason:'Manual synchronization from device page'}:{})).data,onSuccess:()=>qc.invalidateQueries({queryKey:['devices']})});
 const unlock=useMutation({mutationFn:async({id,doorIndex,seconds}:{id:string;doorIndex:number;seconds:number})=>(await api.post(`/devices/${id}/unlock`,{doorIndex,seconds})).data});
 return{...query,create,update,remove,operate,unlock};}
