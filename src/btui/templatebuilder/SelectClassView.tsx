import React from 'react';
import { ALBION_CLASSES, MIDGARD_CLASSES, HIBERNIA_CLASSES } from './ClassData';

interface SelectClassViewProps {
    isBrowseMode: boolean;
    onClassSelect: (classId: number) => void;
    onBack: () => void;
}

export const SelectClassView: React.FC<SelectClassViewProps> = ({ isBrowseMode, onClassSelect, onBack }) => {
    return (
        <div className="w-full h-full flex flex-col p-8 relative overflow-y-auto">
            <button 
                onClick={onBack}
                className="absolute top-4 left-4 flex items-center gap-2 text-neutral-400 hover:text-white transition-colors"
            >
                <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="w-5 h-5">
                    <path strokeLinecap="round" strokeLinejoin="round" d="M10.5 19.5 3 12m0 0 7.5-7.5M3 12h18" />
                </svg>
                Back
            </button>
            <h1 className="text-2xl font-bold text-white mb-8 text-center mt-4">
                {isBrowseMode ? "Browse Templates by Class" : "Select Class"}
            </h1>
            
            <div className="grid grid-cols-3 gap-8 max-w-5xl mx-auto w-full">
                {/* Albion */}
                <div className="flex flex-col gap-2">
                    <h2 className="text-xl font-bold text-red-500 border-b border-red-900/50 pb-2 mb-2">Albion</h2>
                    <div className="flex flex-col gap-1">
                        {ALBION_CLASSES.map(c => (
                            <button 
                                key={c.id} 
                                onClick={() => onClassSelect(c.id)}
                                className={`text-left px-4 py-3 bg-neutral-800 hover:bg-neutral-700 rounded border border-neutral-700 transition-all text-neutral-200 hover:text-white ${isBrowseMode ? 'hover:border-cyan-500/50' : 'hover:border-red-500/50'}`}
                            >
                                {c.name}
                            </button>
                        ))}
                    </div>
                </div>

                {/* Midgard */}
                <div className="flex flex-col gap-2">
                    <h2 className="text-xl font-bold text-blue-500 border-b border-blue-900/50 pb-2 mb-2">Midgard</h2>
                    <div className="flex flex-col gap-1">
                        {MIDGARD_CLASSES.map(c => (
                            <button 
                                key={c.id} 
                                onClick={() => onClassSelect(c.id)}
                                className={`text-left px-4 py-3 bg-neutral-800 hover:bg-neutral-700 rounded border border-neutral-700 transition-all text-neutral-200 hover:text-white ${isBrowseMode ? 'hover:border-cyan-500/50' : 'hover:border-blue-500/50'}`}
                            >
                                {c.name}
                            </button>
                        ))}
                    </div>
                </div>

                {/* Hibernia */}
                <div className="flex flex-col gap-2">
                    <h2 className="text-xl font-bold text-green-500 border-b border-green-900/50 pb-2 mb-2">Hibernia</h2>
                    <div className="flex flex-col gap-1">
                        {HIBERNIA_CLASSES.map(c => (
                            <button 
                                key={c.id} 
                                onClick={() => onClassSelect(c.id)}
                                className={`text-left px-4 py-3 bg-neutral-800 hover:bg-neutral-700 rounded border border-neutral-700 transition-all text-neutral-200 hover:text-white ${isBrowseMode ? 'hover:border-cyan-500/50' : 'hover:border-green-500/50'}`}
                            >
                                {c.name}
                            </button>
                        ))}
                    </div>
                </div>
            </div>
        </div>
    );
};
